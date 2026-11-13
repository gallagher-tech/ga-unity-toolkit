using System;
using System.Reflection;
using DistantLands.Cozy;
using GAToolkit.Examples.DesignerKit;
using UnityEngine;

namespace GAToolkit.Examples.CozyDesigner
{
    /// <summary>
    /// Teaches the shared FieldRows about COZY's "overridable" values: a toggle (does this profile
    /// set it?) plus the value, using COZY's OverrideRange attribute for the slider.
    /// </summary>
    public static class CozyFieldRows
    {
        public static void Register() => FieldRows.AddCustom(t => t == typeof(Overridable<float>), BuildOverridable);

        private static bool BuildOverridable(Transform parent, object target, FieldInfo field, string label, Action onChanged)
        {
            var overrideRange = field.GetCustomAttribute<OverrideRangeAttribute>();
            var boxed = (Overridable<float>)field.GetValue(target);
            float min = overrideRange != null ? overrideRange.MinValue : 0f;
            float max = overrideRange != null ? overrideRange.MaxValue : Mathf.Max(1f, boxed.value * 2f);

            SliderRow row = null;
            row = DesignerUI.SliderRow(parent, label, min, max, boxed.value, v =>
            {
                var o = (Overridable<float>)field.GetValue(target);
                o.value = v;
                field.SetValue(target, o);
                onChanged?.Invoke();
            });
            var toggle = DesignerUI.Toggle(row.Root, boxed.overrideValue, on =>
            {
                var o = (Overridable<float>)field.GetValue(target);
                o.overrideValue = on;
                field.SetValue(target, o);
                row.SetInteractable(on);
                onChanged?.Invoke();
            });
            toggle.transform.SetSiblingIndex(0);
            row.SetInteractable(boxed.overrideValue);
            return true;
        }
    }
}
