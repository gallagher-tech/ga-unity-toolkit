using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace GAToolkit.Examples.DesignerKit
{
    /// <summary>
    /// Builds rows for an object's public fields by reflection: numbers, toggles, choices and
    /// colours, using the field's own Range / Header / ColorUsage attributes. Lets a designer edit
    /// any settings object (COZY FX profiles, water states, buoyancy...) without a hand-written
    /// panel for each one.
    ///
    /// Package-specific field types are added with AddCustom (the COZY designer adds COZY's
    /// "overridable" values this way), so this kit never depends on a package.
    /// </summary>
    public static class FieldRows
    {
        /// <summary>Builds a row for one field and returns true, or returns false to pass.</summary>
        public delegate bool CustomBuilder(Transform parent, object target, FieldInfo field, string label, Action onChanged);

        private class Custom
        {
            public Func<Type, bool> Supports;
            public CustomBuilder Build;
        }

        private static readonly List<Custom> customs = new List<Custom>();

        /// <summary>Fields never shown (internal bookkeeping).</summary>
        public static readonly HashSet<string> Hidden = new HashSet<string>
        {
            "weatherSphere", "runtimeRef", "transitionTimeModifier", "weight", "name", "hideFlags",
        };

        /// <summary>Adds support for another field type. Adding the same builder twice is ignored.</summary>
        public static void AddCustom(Func<Type, bool> supports, CustomBuilder build)
        {
            foreach (var c in customs)
                if (c.Build == build) return;
            customs.Add(new Custom { Supports = supports, Build = build });
        }

        /// <summary>Adds a row for every supported field. Returns how many rows were added.</summary>
        public static int Build(Transform parent, object target, Action onChanged, ICollection<string> skip = null)
        {
            int count = 0;
            if (target == null) return 0;

            foreach (var field in target.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (Hidden.Contains(field.Name) || (skip != null && skip.Contains(field.Name)) ||
                    field.IsDefined(typeof(HideInInspector), true) || field.IsInitOnly)
                    continue;

                var header = field.GetCustomAttribute<HeaderAttribute>();
                if (header != null && IsSupported(field.FieldType)) DesignerUI.Header(parent, header.header);

                if (BuildField(parent, target, field, onChanged))
                    count++;
            }
            return count;
        }

        public static bool IsSupported(Type type)
        {
            if (type == typeof(float) || type == typeof(int) || type == typeof(bool) || type == typeof(Color) || type == typeof(Vector2) ||
                (type.IsEnum && !type.IsDefined(typeof(FlagsAttribute), false)))
                return true;
            foreach (var c in customs)
                if (c.Supports(type)) return true;
            return false;
        }

        /// <summary>Builds a row for one field. Returns false if its type is not supported.</summary>
        public static bool BuildField(Transform parent, object target, FieldInfo field, Action onChanged)
        {
            string label = DesignerUI.Nicify(field.Name);
            Type type = field.FieldType;
            var range = field.GetCustomAttribute<RangeAttribute>();

            if (type == typeof(float))
            {
                float value = (float)field.GetValue(target);
                if (range != null)
                    DesignerUI.SliderRow(parent, label, range.min, range.max, value, v => { field.SetValue(target, v); onChanged?.Invoke(); });
                else
                    DesignerUI.NumberRow(parent, label, value, v => { field.SetValue(target, v); onChanged?.Invoke(); });
                return true;
            }

            if (type == typeof(int))
            {
                int value = (int)field.GetValue(target);
                if (range != null)
                    DesignerUI.SliderRow(parent, label, range.min, range.max, value, v => { field.SetValue(target, Mathf.RoundToInt(v)); onChanged?.Invoke(); }, "0", true);
                else
                    DesignerUI.NumberRow(parent, label, value, v => { field.SetValue(target, Mathf.RoundToInt(v)); onChanged?.Invoke(); });
                return true;
            }

            if (type == typeof(bool))
            {
                DesignerUI.ToggleRow(parent, label, (bool)field.GetValue(target), v => { field.SetValue(target, v); onChanged?.Invoke(); });
                return true;
            }

            if (type == typeof(Color))
            {
                var usage = field.GetCustomAttribute<ColorUsageAttribute>();
                DesignerUI.ColorRow(parent, label, (Color)field.GetValue(target), usage != null && usage.hdr, c => { field.SetValue(target, c); onChanged?.Invoke(); });
                return true;
            }

            if (type.IsEnum && !type.IsDefined(typeof(FlagsAttribute), false))
            {
                var values = Enum.GetValues(type);
                var names = new List<string>();
                object current = field.GetValue(target);
                int index = 0;
                for (int i = 0; i < values.Length; i++)
                {
                    names.Add(DesignerUI.Nicify(values.GetValue(i).ToString()));
                    if (values.GetValue(i).Equals(current)) index = i;
                }
                DesignerUI.ChoiceRow(parent, label, names, index, i => { field.SetValue(target, values.GetValue(i)); onChanged?.Invoke(); });
                return true;
            }

            if (type == typeof(Vector2))
            {
                // Two typed numbers (e.g. a min/max pair).
                var row = DesignerUI.Row(parent, label);
                DesignerUI.Label(row, label);
                for (int axis = 0; axis < 2; axis++)
                {
                    int a = axis;
                    Vector2 v = (Vector2)field.GetValue(target);
                    TMPro.TMP_InputField input = null;
                    input = DesignerUI.InputField(row, v[a].ToString("0.###"), "", null, s =>
                    {
                        var cur = (Vector2)field.GetValue(target);
                        if (!float.TryParse(s, out float f)) { input.SetTextWithoutNotify(cur[a].ToString("0.###")); return; }
                        cur[a] = f;
                        field.SetValue(target, cur);
                        onChanged?.Invoke();
                    }, contentType: TMPro.TMP_InputField.ContentType.DecimalNumber);
                }
                return true;
            }

            foreach (var c in customs)
                if (c.Supports(type) && c.Build(parent, target, field, label, onChanged))
                    return true;

            return false;
        }
    }
}
