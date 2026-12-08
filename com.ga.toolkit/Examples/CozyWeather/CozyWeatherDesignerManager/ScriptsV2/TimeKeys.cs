using DistantLands.Cozy;
using UnityEngine;

namespace GAToolkit.Examples.CozyDesignerV2
{
    /// <summary>
    /// Reading and editing COZY's per-value "same all day" / "changes through the day" settings
    /// (VariableProperty constant / interpolate). Through the day, a colour is a gradient and a
    /// number is a curve over the day (0 = midnight, 0.5 = noon); editing one sets a key at the
    /// time being shown.
    /// </summary>
    public static class TimeKeys
    {
        /// <summary>Keys this close in time (fraction of a day; ~40 min) are treated as the same key.</summary>
        private const float SameKey = 1f / 36f;

        /// <summary>Unity gradients hold at most 8 colour keys.</summary>
        private const int MaxGradientKeys = 8;

        public static bool ByTime(VariableProperty p) => p != null && p.mode == VariableProperty.Mode.interpolate;

        public static Color ColorAt(VariableProperty p, float day) =>
            ByTime(p) && p.gradientVal != null ? p.gradientVal.Evaluate(day) : p.colorVal;

        public static float FloatAt(VariableProperty p, float day) =>
            ByTime(p) && p.curveVal != null && p.curveVal.length > 0 ? p.curveVal.Evaluate(day) : p.floatVal;

        /// <summary>Switches between same-all-day and through-the-day, keeping what's on screen.</summary>
        public static void SetByTime(VariableProperty p, bool byTime, bool isColor, float day)
        {
            if (p == null || ByTime(p) == byTime) return;
            if (byTime)
            {
                // Start the gradient/curve flat at the current value; edits then add keys.
                if (isColor)
                {
                    var c = p.colorVal;
                    p.gradientVal = new Gradient
                    {
                        mode = GradientMode.Blend,
                        colorKeys = new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                        alphaKeys = new[] { new GradientAlphaKey(c.a, 0f), new GradientAlphaKey(c.a, 1f) }
                    };
                }
                else
                {
                    p.curveVal = new AnimationCurve(new Keyframe(0f, p.floatVal), new Keyframe(1f, p.floatVal));
                }
                p.mode = VariableProperty.Mode.interpolate;
            }
            else
            {
                if (isColor) p.colorVal = ColorAt(p, day);
                else p.floatVal = FloatAt(p, day);
                p.mode = VariableProperty.Mode.constant;
            }
        }

        public static void SetColor(VariableProperty p, Color c, float day)
        {
            if (!ByTime(p)) { p.colorVal = c; return; }
            var g = p.gradientVal ?? new Gradient();
            var keys = new System.Collections.Generic.List<GradientColorKey>(g.colorKeys);
            int near = Nearest(keys.ConvertAll(k => k.time), day);
            if (near >= 0 && Mathf.Abs(keys[near].time - day) < SameKey) keys[near] = new GradientColorKey(c, keys[near].time);
            else if (keys.Count < MaxGradientKeys) keys.Add(new GradientColorKey(c, day));
            else keys[near] = new GradientColorKey(c, day);
            keys.Sort((a, b) => a.time.CompareTo(b.time));

            // Midnight wraps: keep both ends the same colour so 23:59 and 00:00 match.
            KeepEndsMatched(keys, day, c);

            var alphas = new System.Collections.Generic.List<GradientAlphaKey>(g.alphaKeys);
            int nearA = Nearest(alphas.ConvertAll(k => k.time), day);
            if (nearA >= 0 && Mathf.Abs(alphas[nearA].time - day) < SameKey) alphas[nearA] = new GradientAlphaKey(c.a, alphas[nearA].time);
            else if (alphas.Count < MaxGradientKeys) alphas.Add(new GradientAlphaKey(c.a, day));
            alphas.Sort((a, b) => a.time.CompareTo(b.time));

            g.SetKeys(keys.ToArray(), alphas.ToArray());
            p.gradientVal = g;
        }

        public static void SetFloat(VariableProperty p, float v, float day)
        {
            if (!ByTime(p)) { p.floatVal = v; return; }
            var curve = p.curveVal ?? new AnimationCurve();
            int found = -1;
            for (int i = 0; i < curve.length; i++)
                if (Mathf.Abs(curve[i].time - day) < SameKey) { found = i; break; }
            if (found >= 0)
            {
                var k = curve[found];
                k.value = v;
                curve.MoveKey(found, k);
            }
            else curve.AddKey(new Keyframe(day, v));

            // Midnight wraps: keep both ends equal.
            if (day < SameKey || day > 1f - SameKey)
            {
                SetEnd(curve, 0f, v);
                SetEnd(curve, 1f, v);
            }
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            p.curveVal = curve;
        }

        /// <summary>Removes every key, leaving the value flat at what's shown now.</summary>
        public static void Flatten(VariableProperty p, bool isColor, float day)
        {
            SetByTime(p, false, isColor, day);
            SetByTime(p, true, isColor, day);
        }

        public static int KeyCount(VariableProperty p, bool isColor)
        {
            if (!ByTime(p)) return 0;
            return isColor ? (p.gradientVal != null ? p.gradientVal.colorKeys.Length : 0) : (p.curveVal != null ? p.curveVal.length : 0);
        }

        /// <summary>A colour gradient's keys as (time, colour with alpha), in time order.</summary>
        public static System.Collections.Generic.List<(float time, Color color)> ColorKeys(VariableProperty p)
        {
            var list = new System.Collections.Generic.List<(float, Color)>();
            if (!ByTime(p) || p.gradientVal == null) return list;
            foreach (var k in p.gradientVal.colorKeys) list.Add((k.time, p.gradientVal.Evaluate(k.time)));
            list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return list;
        }

        /// <summary>
        /// Replaces a colour gradient's keys. Alpha keys are written at the same times as the colour
        /// keys, so each key carries one full colour.
        /// </summary>
        public static void SetColorKeys(VariableProperty p, System.Collections.Generic.List<(float time, Color color)> keys)
        {
            if (p == null || keys.Count == 0) return;
            keys.Sort((a, b) => a.time.CompareTo(b.time));
            int n = Mathf.Min(keys.Count, MaxGradientKeys);
            var colors = new GradientColorKey[n];
            var alphas = new GradientAlphaKey[n];
            for (int i = 0; i < n; i++)
            {
                colors[i] = new GradientColorKey(keys[i].color, keys[i].time);
                alphas[i] = new GradientAlphaKey(keys[i].color.a, keys[i].time);
            }
            var g = p.gradientVal ?? new Gradient { mode = GradientMode.Blend };
            g.SetKeys(colors, alphas);
            p.gradientVal = g;
        }

        /// <summary>A number curve's keys as (time, value), in time order.</summary>
        public static System.Collections.Generic.List<Vector2> CurveKeys(VariableProperty p)
        {
            var list = new System.Collections.Generic.List<Vector2>();
            if (!ByTime(p) || p.curveVal == null) return list;
            for (int i = 0; i < p.curveVal.length; i++) list.Add(new Vector2(p.curveVal[i].time, p.curveVal[i].value));
            list.Sort((a, b) => a.x.CompareTo(b.x));
            return list;
        }

        /// <summary>Replaces a number curve's keys, with smooth (eased) changes between them.</summary>
        public static void SetCurveKeys(VariableProperty p, System.Collections.Generic.List<Vector2> keys)
        {
            if (p == null || keys.Count == 0) return;
            keys.Sort((a, b) => a.x.CompareTo(b.x));
            var curve = new AnimationCurve();
            foreach (var k in keys) curve.AddKey(new Keyframe(k.x, k.y));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            p.curveVal = curve;
        }

        /// <summary>Unity gradients hold at most 8 colour keys.</summary>
        public const int MaxColorKeys = MaxGradientKeys;

        private static int Nearest(System.Collections.Generic.List<float> times, float t)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < times.Count; i++)
            {
                float d = Mathf.Abs(times[i] - t);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        private static void KeepEndsMatched(System.Collections.Generic.List<GradientColorKey> keys, float day, Color c)
        {
            if (keys.Count < 2) return;
            bool editedEnd = day < SameKey || day > 1f - SameKey;
            if (!editedEnd) return;
            if (keys[0].time < SameKey) keys[0] = new GradientColorKey(c, keys[0].time);
            int last = keys.Count - 1;
            if (keys[last].time > 1f - SameKey) keys[last] = new GradientColorKey(c, keys[last].time);
        }

        private static void SetEnd(AnimationCurve curve, float time, float v)
        {
            for (int i = 0; i < curve.length; i++)
            {
                if (!Mathf.Approximately(curve[i].time, time)) continue;
                var k = curve[i];
                k.value = v;
                curve.MoveKey(i, k);
                return;
            }
            curve.AddKey(new Keyframe(time, v));
        }
    }
}
