using System;
using System.Collections.Generic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>Which CoherentWarAI configuration a long-term run (T-0632) exercises.</summary>
    public enum LongTermVariant
    {
        None, On, Off, NoDrill, NoPosture, NoDoctrine, NoPostureNoDoctrine,
        OnlyPosture, OnlyDoctrine, OnlyOrders, OnlyScoring, OnlyFiefs, OnlyBandits,
        NoOrders, NoScoring, NoFiefs, NoBandits
    }

    /// <summary>
    /// Engine-free helpers of the long-term variants: picks the variant from the text of the harness
    /// run.cfg and says which value a feature switch must have in each variant.
    /// </summary>
    public static class LongTermVariants
    {
        public const string IdPrefix = "coherentwarai.longterm-";

        // The feature groups of the ablation (T-0632). Every switch that can change what a lord or a garrison does
        // is in exactly one group; the others only show or report something.
        private static readonly string[] Posture = { "EnableDefensivePosture" };
        private static readonly string[] Doctrine = { "EnableMarshalDoctrine" };
        private static readonly string[] Orders = { "EnableChainOfCommand", "EnableNavalOrders" };
        private static readonly string[] Bandits = { "EnableBanditHunting" };

        private static readonly string[] Scoring =
        {
            "EnableTargetDeGreed", "CountNearbyDefenders", "EnableCommitmentHysteresis", "EnableCoordination", "EnableEnemyFocus",
            "EnableDistractionExploit", "EnableSightingNetwork", "EnableScoutSkill", "EnableKnowledgeWeight"
        };

        private static readonly string[] Fiefs =
        {
            "EnableGarrisonThreatAwareness", "EnableBorderDrill", "EnableGuardPatrols", "EnableChokepointAnalysis", "EnableGatewayDefense"
        };

        private static readonly Dictionary<LongTermVariant, Definition> Table = new Dictionary<LongTermVariant, Definition>
        {
            { LongTermVariant.On, Without("on") },
            { LongTermVariant.Off, Only("off") },
            { LongTermVariant.NoDrill, Without("nodrill", new[] { "EnableBorderDrill" }) },
            { LongTermVariant.NoPosture, Without("noposture", Posture) },
            { LongTermVariant.NoDoctrine, Without("nodoctrine", Doctrine) },
            { LongTermVariant.NoPostureNoDoctrine, Without("noposture-nodoctrine", Posture, Doctrine) },
            { LongTermVariant.OnlyPosture, Only("only-posture", Posture) },
            { LongTermVariant.OnlyDoctrine, Only("only-doctrine", Doctrine) },
            { LongTermVariant.OnlyOrders, Only("only-orders", Orders) },
            { LongTermVariant.OnlyScoring, Only("only-scoring", Scoring) },
            { LongTermVariant.OnlyFiefs, Only("only-fiefs", Fiefs) },
            { LongTermVariant.OnlyBandits, Only("only-bandits", Bandits) },
            { LongTermVariant.NoOrders, Without("noorders", Orders) },
            { LongTermVariant.NoScoring, Without("noscoring", Scoring) },
            { LongTermVariant.NoFiefs, Without("nofiefs", Fiefs) },
            { LongTermVariant.NoBandits, Without("nobandits", Bandits) },
        };

        /// <summary>Every feature at the default of the code except the named switches.</summary>
        private static Definition Without(string name, params string[][] groups)
        {
            return new Definition(name, true, groups);
        }

        /// <summary>Every feature off except the named switches, which are on even when the code has them off by default.</summary>
        private static Definition Only(string name, params string[][] groups)
        {
            return new Definition(name, false, groups);
        }

        private sealed class Definition
        {
            public Definition(string name, bool startsFromOn, string[][] groups)
            {
                Name = name;
                StartsFromOn = startsFromOn;
                Switches = new HashSet<string>(StringComparer.Ordinal);
                foreach (string[] group in groups)
                {
                    Switches.UnionWith(group);
                }
            }

            public string Name { get; }

            public bool StartsFromOn { get; }

            public HashSet<string> Switches { get; }
        }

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
            foreach (KeyValuePair<LongTermVariant, Definition> pair in Table)
            {
                if (IdPrefix + pair.Value.Name == id)
                {
                    return pair.Key;
                }
            }

            return LongTermVariant.None;
        }

        public static string Id(LongTermVariant variant)
        {
            return IdPrefix + Name(variant);
        }

        public static string Name(LongTermVariant variant)
        {
            Definition definition;
            return Table.TryGetValue(variant, out definition) ? definition.Name : "none";
        }

        /// <summary>The detailed decision log: off for the comparisons with on (what players get), on otherwise.</summary>
        public static bool DetailedLog(LongTermVariant variant)
        {
            return variant == LongTermVariant.None || variant == LongTermVariant.NoDrill;
        }

        /// <summary>
        /// A feature switch: CountNearbyDefenders (not on the MCM page, but it changes target scores) and every
        /// Enable* and Show* bool except EnableLogging and EnableNavalCrashGuard, which stays on in every variant
        /// so that a run survives the War Sails party AI.
        /// </summary>
        public static bool IsSwitch(string name)
        {
            if (name == null || name == "EnableLogging" || name == "EnableNavalCrashGuard")
            {
                return false;
            }

            return name == "CountNearbyDefenders" || name.StartsWith("Enable", StringComparison.Ordinal) || name.StartsWith("Show", StringComparison.Ordinal);
        }

        /// <summary>Value a switch must have in the variant; <paramref name="codeDefault"/> is the default of the code.</summary>
        public static bool ExpectedSwitch(LongTermVariant variant, string name, bool codeDefault)
        {
            Definition definition;
            if (!Table.TryGetValue(variant, out definition))
            {
                return codeDefault;
            }

            bool named = definition.Switches.Contains(name);
            return definition.StartsFromOn ? codeDefault && !named : named;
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
