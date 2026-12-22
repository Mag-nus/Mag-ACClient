using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Builds a native AC-styled <see cref="ModScrollPanel"/> from any settings object whose properties are annotated with <see cref="ModSettingAttribute"/>.
    /// </summary>
    public static class ModSettingsUiBuilder
    {
        public static ModControl Build(object settingsInstance, Action onChanged = null)
        {
            var root = new ModScrollPanel { FillWidth = true, FillHeight = true, Padding = 6, Spacing = 6 };
            if (settingsInstance == null)
                return root;

            var byCategory = new Dictionary<string, List<(PropertyInfo Prop, ModSettingAttribute Attr)>>(StringComparer.OrdinalIgnoreCase);
            var props = settingsInstance.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
            for (var i = 0; i < props.Length; i++)
            {
                var p = props[i];
                if (!p.CanRead || !p.CanWrite)
                    continue;

                var attr = p.GetCustomAttribute<ModSettingAttribute>();
                if (attr == null)
                    continue;

                if (!byCategory.TryGetValue(attr.Category, out var list))
                {
                    list = new List<(PropertyInfo, ModSettingAttribute)>();
                    byCategory[attr.Category] = list;
                }
                list.Add((p, attr));
            }

            if (byCategory.Count == 0)
            {
                root.Add(new ModLabel { Text = "No configurable settings exposed.", Color = ModColor.Gray, FillWidth = true });
                return root;
            }

            foreach (var kv in byCategory)
            {
                root.Add(new ModLabel { Text = kv.Key, Color = ModColor.Gold, FillWidth = true, Height = 20 });

                for (var i = 0; i < kv.Value.Count; i++)
                {
                    var (prop, attr) = kv.Value[i];
                    var row = BuildRow(settingsInstance, prop, attr, onChanged);
                    if (row != null)
                        root.Add(row);
                }
            }

            return root;
        }

        private static ModControl BuildRow(object instance, PropertyInfo prop, ModSettingAttribute attr, Action onChanged)
        {
            var t = prop.PropertyType;
            var current = prop.GetValue(instance);

            if (t == typeof(bool))
            {
                var cb = new ModCheckbox
                {
                    Label = attr.Label,
                    Tooltip = attr.Description,
                    IsChecked = current is bool b && b,
                    FillWidth = true
                };
                cb.CheckedChanged += v =>
                {
                    prop.SetValue(instance, v);
                    onChanged?.Invoke();
                };
                return cb;
            }

            var row = new ModPanel
            {
                LayoutMode = ModLayoutMode.HorizontalStack,
                FillWidth = true,
                Height = 24,
                Padding = 0,
                Spacing = 6,
                Tooltip = attr.Description
            };
            row.Add(new ModLabel { Text = attr.Label, Width = 150, Height = 22, Tooltip = attr.Description });

            if (t == typeof(int) || t == typeof(float) || t == typeof(double))
            {
                var val = Convert.ToSingle(current ?? 0f, CultureInfo.InvariantCulture);
                var slider = new ModSlider
                {
                    Min = attr.Min,
                    Max = attr.Max > attr.Min ? attr.Max : attr.Min + 100f,
                    Step = t == typeof(int) ? MathF.Max(1f, attr.Step) : attr.Step,
                    Value = val,
                    ValueFormat = t == typeof(int) ? "0" : "0.##",
                    FillWidth = true,
                    Height = 22,
                    Tooltip = attr.Description
                };
                slider.ValueChanged += next =>
                {
                    if (t == typeof(int))
                        prop.SetValue(instance, (int)MathF.Round(next));
                    else if (t == typeof(double))
                        prop.SetValue(instance, (double)next);
                    else
                        prop.SetValue(instance, next);
                    onChanged?.Invoke();
                };
                row.Add(slider);
                return row;
            }

            if (t.IsEnum)
            {
                var names = Enum.GetNames(t);
                var combo = new ModComboBox { FillWidth = true, Height = 22, Tooltip = attr.Description };
                for (var i = 0; i < names.Length; i++)
                    combo.Items.Add(names[i]);
                var curName = current?.ToString() ?? string.Empty;
                combo.SelectedIndex = Array.FindIndex(names, n => string.Equals(n, curName, StringComparison.OrdinalIgnoreCase));
                combo.SelectedIndexChanged += idx =>
                {
                    if (idx >= 0 && idx < names.Length && Enum.TryParse(t, names[idx], out var parsed))
                    {
                        prop.SetValue(instance, parsed);
                        onChanged?.Invoke();
                    }
                };
                row.Add(combo);
                return row;
            }

            if (t == typeof(string))
            {
                var box = new ModTextBox
                {
                    Text = current as string ?? string.Empty,
                    FillWidth = true,
                    Height = 22,
                    Tooltip = attr.Description
                };
                box.TextChanged += txt =>
                {
                    prop.SetValue(instance, txt);
                    onChanged?.Invoke();
                };
                row.Add(box);
                return row;
            }

            return null;
        }
    }
}
