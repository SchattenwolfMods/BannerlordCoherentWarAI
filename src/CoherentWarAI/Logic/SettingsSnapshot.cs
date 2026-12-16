using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Reads every setting of a settings object as name=value pairs, by reflection, so the
    /// session header lists all of them and a setting added later cannot be forgotten.
    /// Takes the public settable properties and public fields the object's own type declares
    /// (the MCM page and the plain settings object both qualify); read-only members, static
    /// members, buttons (delegates) and members of base classes are not settings and are
    /// skipped. A value with a readable <c>SelectedValue</c> (MCM's dropdown) shows that
    /// choice. All values are formatted culture-invariant.
    /// Engine-free so it is unit-tested.
    /// </summary>
    public static class SettingsSnapshot
    {
        /// <summary>The settings of <paramref name="settings"/>: fields first, then properties, each in declaration order; empty for null.</summary>
        public static List<KeyValuePair<string, string>> Capture(object settings)
        {
            List<KeyValuePair<string, string>> pairs = new List<KeyValuePair<string, string>>();
            if (settings == null)
            {
                return pairs;
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            Type type = settings.GetType();

            List<KeyValuePair<int, KeyValuePair<string, string>>> ordered = new List<KeyValuePair<int, KeyValuePair<string, string>>>();
            foreach (PropertyInfo property in type.GetProperties(flags))
            {
                if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0
                    || typeof(Delegate).IsAssignableFrom(property.PropertyType))
                {
                    continue;
                }
                ordered.Add(new KeyValuePair<int, KeyValuePair<string, string>>(
                    property.MetadataToken, new KeyValuePair<string, string>(property.Name, Format(property.GetValue(settings, null)))));
            }
            foreach (FieldInfo field in type.GetFields(flags))
            {
                if (field.IsInitOnly || typeof(Delegate).IsAssignableFrom(field.FieldType))
                {
                    continue;
                }
                ordered.Add(new KeyValuePair<int, KeyValuePair<string, string>>(
                    field.MetadataToken, new KeyValuePair<string, string>(field.Name, Format(field.GetValue(settings)))));
            }

            foreach (KeyValuePair<int, KeyValuePair<string, string>> item in ordered.OrderBy(entry => entry.Key))
            {
                pairs.Add(item.Value);
            }
            return pairs;
        }

        /// <summary>
        /// The settings of <paramref name="current"/> that differ from <paramref name="previous"/>, as
        /// <c>Name=value (was old)</c>; a setting missing from <paramref name="previous"/> reads <c>(new)</c>.
        /// </summary>
        public static List<string> Changes(IList<KeyValuePair<string, string>> previous, IList<KeyValuePair<string, string>> current)
        {
            Dictionary<string, string> before = new Dictionary<string, string>(StringComparer.Ordinal);
            if (previous != null)
            {
                foreach (KeyValuePair<string, string> pair in previous)
                {
                    before[pair.Key] = pair.Value;
                }
            }

            List<string> changes = new List<string>();
            if (current == null)
            {
                return changes;
            }
            foreach (KeyValuePair<string, string> pair in current)
            {
                if (!before.TryGetValue(pair.Key, out string old))
                {
                    changes.Add(pair.Key + "=" + pair.Value + " (new)");
                }
                else if (!string.Equals(old, pair.Value, StringComparison.Ordinal))
                {
                    changes.Add(pair.Key + "=" + pair.Value + " (was " + old + ")");
                }
            }
            return changes;
        }

        /// <summary>One <c>Name=value</c> text per setting.</summary>
        public static List<string> Lines(IList<KeyValuePair<string, string>> pairs)
        {
            List<string> lines = new List<string>(pairs.Count);
            foreach (KeyValuePair<string, string> pair in pairs)
            {
                lines.Add(pair.Key + "=" + pair.Value);
            }
            return lines;
        }

        private static string Format(object value)
        {
            if (value == null)
            {
                return "null";
            }

            PropertyInfo selected = value.GetType().GetProperty("SelectedValue", BindingFlags.Public | BindingFlags.Instance);
            if (selected != null && selected.CanRead && selected.GetIndexParameters().Length == 0)
            {
                value = selected.GetValue(value, null);
                if (value == null)
                {
                    return "null";
                }
            }

            if (value is float single)
            {
                return single.ToString("R", CultureInfo.InvariantCulture);
            }
            IFormattable formattable = value as IFormattable;
            return formattable != null ? formattable.ToString(null, CultureInfo.InvariantCulture) : value.ToString();
        }
    }
}
