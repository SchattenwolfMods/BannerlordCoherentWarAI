using System.Text.RegularExpressions;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// The one-time change of "Lords defend by default" to off (T-0632). MCM stores values under
    /// the property name, so renaming the property makes every saved file take the new default.
    /// This finds a saved "on" of the old name, so it can be logged, and replaces that entry, so
    /// it is found only once. Engine-free so it is unit-tested.
    /// </summary>
    public static class PostureDefaultMigration
    {
        public const string LogLine = "Lords defend by default: on -> off (T-0632 default change)";

        private static readonly Regex OldEntryOn = new Regex("\"EnableDefensivePosture\"\\s*:\\s*true\\b");
        private static readonly Regex NewKey = new Regex("\"EnableFixedRoles\"\\s*:");

        /// <summary>True when the saved settings file holds the old key switched on and not yet the new key.</summary>
        public static bool ResetsSavedOn(string savedJson)
        {
            return savedJson != null && OldEntryOn.IsMatch(savedJson) && !NewKey.IsMatch(savedJson);
        }

        /// <summary>The saved settings with the old entry replaced by the new one, off; everything else unchanged.</summary>
        public static string Migrate(string savedJson)
        {
            return ResetsSavedOn(savedJson) ? OldEntryOn.Replace(savedJson, "\"EnableFixedRoles\": false", 1) : savedJson;
        }
    }
}
