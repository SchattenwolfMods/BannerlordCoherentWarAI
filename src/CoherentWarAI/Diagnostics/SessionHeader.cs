using System;
using System.Collections.Generic;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;

namespace CoherentWarAI.Diagnostics
{
    /// <summary>
    /// The head of every log: which build wrote it (mod version, git commit, game version)
    /// and every setting as name=value, so whoever reads the log knows exactly what ran.
    /// The settings come from the MCM page by reflection (see <see cref="SettingsSnapshot"/>),
    /// so a setting added later is listed without touching this class. Later changes are
    /// logged as they happen. Main thread only; writes nothing when logging is off.
    /// </summary>
    internal static class SessionHeader
    {
        private static List<KeyValuePair<string, string>> _last = new List<KeyValuePair<string, string>>();

        /// <summary>Writes the header; call right after <see cref="WarAiLog.Start"/>.</summary>
        public static void Write()
        {
            if (!WarAiLog.Enabled)
            {
                return;
            }

            try
            {
                _last = Capture();
                WarAiLog.WriteSessionHeader(Lines(_last));
            }
            catch (Exception exception)
            {
                // The header is a convenience: failing to build it must not cost the log.
                WarAiLog.ErrorOnce("SessionHeader.Write", exception);
            }
        }

        /// <summary>
        /// Compares the settings with the ones last written and logs what differs, one
        /// <c>[Settings]</c> line per check that found a change. Cheap enough to call hourly.
        /// </summary>
        public static void LogChanges()
        {
            if (!WarAiLog.Enabled)
            {
                return;
            }

            try
            {
                List<KeyValuePair<string, string>> now = Capture();
                List<string> changes = SettingsSnapshot.Changes(_last, now);
                if (changes.Count == 0)
                {
                    return;
                }

                _last = now;
                WarAiLog.UpdateSessionHeader(Lines(now));
                WarAiLog.WriteEvent("Settings", "changed: " + string.Join(", ", changes.ToArray()));
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("SessionHeader.LogChanges", exception);
            }
        }

        private static List<string> Lines(List<KeyValuePair<string, string>> settings)
        {
            List<string> lines = new List<string>(settings.Count + 2)
            {
                "[Session] CoherentWarAI " + BuildInfo.ModVersion + ", commit " + BuildInfo.Commit
                    + ", game " + GameVersion() + ", settings follow as [Settings] name=value"
            };
            foreach (string line in SettingsSnapshot.Lines(settings))
            {
                lines.Add("[Settings] " + line);
            }
            return lines;
        }

        /// <summary>The settings page when MCM provides it, otherwise the plain object the logic reads.</summary>
        private static List<KeyValuePair<string, string>> Capture()
        {
            object source = CoherentWarAIMcmSettings.Instance ?? (object)CoherentWarAISettings.Current;
            return SettingsSnapshot.Capture(source);
        }

        private static string GameVersion()
        {
            try
            {
                return TaleWorlds.Library.ApplicationVersion.FromParametersFile().ToString();
            }
            catch (Exception)
            {
                return "unknown";
            }
        }
    }
}
