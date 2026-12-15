using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TestRig.Harness.Logic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// Waits shared by the scenarios: the map must be up before a scenario acts on the campaign, and a
    /// player encounter has to be started the way vanilla does before any settlement menu is used.
    /// Every wait is soft: it ends at its own deadline so the caller reports a failed check instead of
    /// the runner throwing or the game crashing.
    /// </summary>
    internal static class ScenarioWaits
    {
        private const double MapReadySeconds = 120;
        private const double MenuSeconds = 30;
        private const double HardMargin = 5;

        private static PropertyInfo _instance;
        private static PropertyInfo _isReady;

        /// <summary>True when no loading window is up and the map screen (when found) reports IsReady.</summary>
        public static bool IsMapReady()
        {
            if (Campaign.Current == null || LoadingWindow.IsLoadingWindowActive)
            {
                return false;
            }
            try
            {
                if (_instance == null || _isReady == null)
                {
                    foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (assembly.GetName().Name != "SandBox.View")
                        {
                            continue;
                        }
                        Type type = assembly.GetType("SandBox.View.Map.MapScreen", false);
                        if (type != null)
                        {
                            _instance = type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                            _isReady = type.GetProperty("IsReady", BindingFlags.Public | BindingFlags.Instance);
                        }
                        break;
                    }
                }
                object screen = _instance?.GetValue(null, null);
                if (screen == null || _isReady == null)
                {
                    return false;
                }
                return (bool)_isReady.GetValue(screen, null);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Waits until <see cref="IsMapReady"/> (up to 120 s). Check the result with IsMapReady afterwards.</summary>
        public static IEnumerable<ScenarioStep> WaitForMap()
        {
            Stopwatch deadline = Stopwatch.StartNew();
            yield return ScenarioStep.Until(() => IsMapReady() || deadline.Elapsed.TotalSeconds >= MapReadySeconds,
                MapReadySeconds + HardMargin, "map screen ready, no loading window");
            // One more tick so a freshly ready map has run its first frame.
            yield return ScenarioStep.Ticks(1);
        }

        public static string CurrentMenuId()
        {
            var context = Campaign.Current?.CurrentMenuContext;
            return context?.GameMenu?.StringId;
        }

        /// <summary>
        /// Starts the settlement encounter of the main party with the castle (the party is not moved) and
        /// waits for the menu "castle". A player-owned castle gives direct access, so vanilla's own
        /// castle_outside on-init switches to "castle" by itself. Soft: ends at 30 s, the caller checks
        /// <see cref="CurrentMenuId"/>. Does nothing when an encounter is already running.
        /// </summary>
        public static IEnumerable<ScenarioStep> EnterCastle(Settlement castle)
        {
            if (PlayerEncounter.Current != null)
            {
                yield break;
            }
            EncounterManager.StartSettlementEncounter(TaleWorlds.CampaignSystem.Party.MobileParty.MainParty, castle);
            Stopwatch deadline = Stopwatch.StartNew();
            yield return ScenarioStep.Until(() => CurrentMenuId() == "castle" || deadline.Elapsed.TotalSeconds >= MenuSeconds,
                MenuSeconds + HardMargin, "menu 'castle'");
        }
    }
}
