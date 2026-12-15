using System;
using System.Collections.Generic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>Which CoherentWarAI configuration a long-term run (T-0632) exercises.</summary>
    public enum LongTermVariant { None, On, Off, NoDrill, NoPosture, NoDoctrine, NoPostureNoDoctrine }

    /// <summary>
    /// Engine-free helpers of the long-term variants: picks the variant from the text of the harness
    /// run.cfg and says which value a feature switch must have in each variant.
    /// </summary>
    public static class LongTermVariants
    {
        public const string OnId = "coherentwarai.longterm-on";
        public const string OffId = "coherentwarai.longterm-off";
        public const string NoDrillId = "coherentwarai.longterm-nodrill";
        public const string NoPostureId = "coherentwarai.longterm-noposture";
        public const string NoDoctrineId = "coherentwarai.longterm-nodoctrine";
        public const string NoPostureNoDoctrineId = "coherentwarai.longterm-noposture-nodoctrine";

        /// <summary>
        /// Variant named by the <c>health=</c> line of a run.cfg text (comma-separated scenario ids, first
        /// longterm id wins); None for null text, no health line or no longterm id.
        /// </summary>
        public static LongTermVariant FromRunConfig(string text)
        {
            if (text == null)
            {
                return LongTermVariant.None;
            }

            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq < 0 || !string.Equals(line.Substring(0, eq).Trim(), "health", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (string entry in line.Substring(eq + 1).Split(','))
                {
                    LongTermVariant variant = FromId(entry.Trim());
                    if (variant != LongTermVariant.None)
                    {
                        return variant;
                    }
                }
            }

            return LongTermVariant.None;
        }

        public static LongTermVariant FromId(string id)
        {
            switch (id)
            {
                case OnId: return LongTermVariant.On;
                case OffId: return LongTermVariant.Off;
                case NoDrillId: return LongTermVariant.NoDrill;
                case NoPostureId: return LongTermVariant.NoPosture;
                case NoDoctrineId: return LongTermVariant.NoDoctrine;
                case NoPostureNoDoctrineId: return LongTermVariant.NoPostureNoDoctrine;
                default: return LongTermVariant.None;
            }
        }

        public static string Name(LongTermVariant variant)
        {
            switch (variant)
            {
                case LongTermVariant.On: return "on";
                case LongTermVariant.Off: return "off";
                case LongTermVariant.NoDrill: return "nodrill";
                case LongTermVariant.NoPosture: return "noposture";
                case LongTermVariant.NoDoctrine: return "nodoctrine";
                case LongTermVariant.NoPostureNoDoctrine: return "noposture-nodoctrine";
                default: return "none";
            }
        }

        /// <summary>The detailed decision log: off for the comparisons with on (what players get), on otherwise.</summary>
        public static bool DetailedLog(LongTermVariant variant)
        {
            return variant == LongTermVariant.None || variant == LongTermVariant.NoDrill;
        }

        /// <summary>
        /// A feature switch: every Enable* and Show* bool except EnableLogging and EnableNavalCrashGuard, which
        /// stays on in every variant so that a run survives the War Sails party AI.
        /// </summary>
        public static bool IsSwitch(string name)
        {
            if (name == null || name == "EnableLogging" || name == "EnableNavalCrashGuard")
            {
                return false;
            }

            return name.StartsWith("Enable", StringComparison.Ordinal) || name.StartsWith("Show", StringComparison.Ordinal);
        }

        /// <summary>Value a switch must have in the variant; <paramref name="codeDefault"/> is the default of the code.</summary>
        public static bool ExpectedSwitch(LongTermVariant variant, string name, bool codeDefault)
        {
            switch (variant)
            {
                case LongTermVariant.Off:
                    return false;
                case LongTermVariant.NoDrill:
                    return name == "EnableBorderDrill" ? false : codeDefault;
                case LongTermVariant.NoPosture:
                    return name == "EnableDefensivePosture" ? false : codeDefault;
                case LongTermVariant.NoDoctrine:
                    return name == "EnableMarshalDoctrine" ? false : codeDefault;
                case LongTermVariant.NoPostureNoDoctrine:
                    return name == "EnableDefensivePosture" || name == "EnableMarshalDoctrine" ? false : codeDefault;
                default:
                    return codeDefault;
            }
        }

        /// <summary>Names of the bool switches that differ from the expectation; empty when the variant is in force.</summary>
        public static List<string> Mismatches(LongTermVariant variant, IDictionary<string, bool> actual, IDictionary<string, bool> codeDefaults)
        {
            var bad = new List<string>();
            foreach (KeyValuePair<string, bool> pair in actual)
            {
                bool def;
                if (!IsSwitch(pair.Key) || !codeDefaults.TryGetValue(pair.Key, out def))
                {
                    continue;
                }

                if (pair.Value != ExpectedSwitch(variant, pair.Key, def))
                {
                    bad.Add(pair.Key);
                }
            }

            return bad;
        }
    }
}
