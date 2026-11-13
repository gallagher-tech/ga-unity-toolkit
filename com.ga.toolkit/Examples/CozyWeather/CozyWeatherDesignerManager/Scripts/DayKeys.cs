using System.Collections.Generic;
using DistantLands.Cozy;
using GAToolkit.Weather.Cozy;
using UnityEngine;

using GAToolkit.Examples.DesignerKit;

namespace GAToolkit.Examples.CozyDesigner
{
    /// <summary>
    /// Edits COZY atmosphere values that change through the day, one day moment at a time.
    ///
    /// Each value keeps a colour (or number) per moment. Whenever one changes, or the set of
    /// active moments changes, COZY's gradient (or curve) is rebuilt with one key per active
    /// moment. Midnight is always on and keys both ends of the day so the value wraps smoothly.
    ///
    /// The first edit replaces COZY's original gradient with these keys; until then a value
    /// keeps whatever gradient it came with.
    /// </summary>
    public class DayKeys
    {
        private class Keys
        {
            public readonly Color[] Colors = new Color[8];
            public readonly float[] Floats = new float[8];
        }

        private readonly Dictionary<VariableProperty, Keys> keys = new Dictionary<VariableProperty, Keys>();
        private readonly CozyWeather sphere;

        public DayKeys(CozyWeather sphere) => this.sphere = sphere;

        public static int IndexOf(DayMoment moment) => System.Array.IndexOf(DayMoments.All, moment);

        public float Position(DayMoment moment) => DayMoments.GradientPosition(sphere, DayMoments.Hour(moment, sphere));

        /// <summary>Gradient position (0-1) for the sphere's current time.</summary>
        public float CurrentPosition =>
            sphere == null ? 0f : (sphere.usePhysicalSunHeight ? sphere.modifiedDayPercentage : sphere.dayPercentage);

        public bool IsByDay(VariableProperty p) => p.mode == VariableProperty.Mode.interpolate;

        /// <summary>The value COZY is showing right now.</summary>
        public Color ColorNow(VariableProperty p) =>
            IsByDay(p) && p.gradientVal != null ? p.gradientVal.Evaluate(CurrentPosition) : p.colorVal;

        public float FloatNow(VariableProperty p) =>
            IsByDay(p) && p.curveVal != null ? p.curveVal.Evaluate(CurrentPosition) : p.floatVal;

        private Keys Get(VariableProperty p)
        {
            if (keys.TryGetValue(p, out var k)) return k;
            // First touch: sample what the value is at each moment right now.
            k = new Keys();
            for (int i = 0; i < DayMoments.All.Length; i++)
            {
                float t = Position(DayMoments.All[i]);
                bool byDay = IsByDay(p);
                k.Colors[i] = byDay && p.gradientVal != null ? p.gradientVal.Evaluate(t) : p.colorVal;
                k.Floats[i] = byDay && p.curveVal != null ? p.curveVal.Evaluate(t) : p.floatVal;
            }
            keys[p] = k;
            return k;
        }

        public Color GetColor(VariableProperty p, DayMoment m) => Get(p).Colors[IndexOf(m)];
        public float GetFloat(VariableProperty p, DayMoment m) => Get(p).Floats[IndexOf(m)];

        public void SetColor(VariableProperty p, DayMoment m, Color c, DayMoment active, bool isColor)
        {
            Get(p).Colors[IndexOf(m)] = c;
            Rebuild(p, active, isColor);
        }

        public void SetFloat(VariableProperty p, DayMoment m, float v, DayMoment active, bool isColor)
        {
            Get(p).Floats[IndexOf(m)] = v;
            Rebuild(p, active, isColor);
        }

        /// <summary>Switches a value between one value all day and a value per moment.</summary>
        public void SetByDay(VariableProperty p, bool byDay, DayMoment active, bool isColor)
        {
            if (byDay == IsByDay(p)) return;
            if (byDay)
            {
                // Start every moment at the current single value.
                var k = Get(p);
                for (int i = 0; i < 8; i++)
                {
                    k.Colors[i] = p.colorVal;
                    k.Floats[i] = p.floatVal;
                }
                p.mode = VariableProperty.Mode.interpolate;
                Rebuild(p, active, isColor);
            }
            else
            {
                p.colorVal = ColorNow(p);
                p.floatVal = FloatNow(p);
                p.mode = VariableProperty.Mode.constant;
            }
        }

        /// <summary>Re-keys every by-day value after the active moments changed.</summary>
        public void RebuildAll(IEnumerable<(VariableProperty prop, bool isColor)> props, DayMoment active)
        {
            // Sample everything first, so nothing is re-sampled from an already rebuilt gradient.
            var list = new List<(VariableProperty prop, bool isColor)>(props);
            foreach (var (prop, _) in list)
                if (IsByDay(prop)) Get(prop);
            foreach (var (prop, isColor) in list)
                if (IsByDay(prop)) Rebuild(prop, active, isColor);
        }

        private void Rebuild(VariableProperty p, DayMoment active, bool isColor)
        {
            var k = Get(p);
            active |= DayMoment.Midnight;

            var points = new List<(float t, int i)>();
            for (int i = 0; i < DayMoments.All.Length; i++)
            {
                var m = DayMoments.All[i];
                if ((active & m) == 0) continue;
                if (m == DayMoment.Midnight)
                {
                    points.Add((0f, i));
                    points.Add((1f, i));
                }
                else points.Add((Position(m), i));
            }
            points.Sort((a, b) => a.t.CompareTo(b.t));

            if (isColor)
            {
                int n = Mathf.Min(points.Count, 8);
                var colorKeys = new GradientColorKey[n];
                for (int j = 0; j < n; j++)
                    colorKeys[j] = new GradientColorKey(k.Colors[points[j].i], points[j].t);
                var alphaKeys = p.gradientVal != null && p.gradientVal.alphaKeys.Length > 0
                    ? p.gradientVal.alphaKeys
                    : new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };
                var g = new Gradient { mode = GradientMode.Blend };
                g.SetKeys(colorKeys, alphaKeys);
                p.gradientVal = g;
            }
            else
            {
                var frames = new Keyframe[points.Count];
                for (int j = 0; j < points.Count; j++)
                    frames[j] = new Keyframe(points[j].t, k.Floats[points[j].i]);
                var curve = new AnimationCurve(frames);
                for (int j = 0; j < curve.length; j++) curve.SmoothTangents(j, 0f);
                p.curveVal = curve;
            }
        }
    }
}
