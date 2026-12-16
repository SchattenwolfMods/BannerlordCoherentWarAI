using CoherentWarAI.Diagnostics;
using CoherentWarAI.Models;
using TaleWorlds.CampaignSystem;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Writes the daily summary block of the detailed log at the END of the daily tick chain, so
    /// its counters hold what every feature did in that same pass (posture, chain of command,
    /// route analysis, ...) and not the previous day's. The engine fires listeners of one event
    /// in reverse registration order, so this behavior is registered first in
    /// <see cref="SubModule"/> and therefore runs last. Features the engine ticks per settlement
    /// or per party (border drill grants, patrol decisions) are counted whenever those ticks
    /// fall, and show up in the block of the pass after them.
    /// </summary>
    public class DaySummaryBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
        }

        /// <summary>Nothing to save: the summary only reads counters.</summary>
        public override void SyncData(IDataStore dataStore)
        {
        }

        private void OnDailyTick()
        {
            WriteBlock(false);
        }

        /// <summary>
        /// Writes the block and starts the next day's counters. <paramref name="partial"/> is the
        /// block of a game that ends mid-day (see <see cref="SubModule.OnGameEnd"/>).
        /// </summary>
        internal static void WriteBlock(bool partial)
        {
            // Diagnostics are their own feature with their own switch: the counters are fed by
            // target scoring, which runs regardless of what the other features do, so they must be
            // reported and reset even when nothing else runs.
            WarAiLog.BeginDaySummary(partial);
            WarAiStats.FlushDaily(partial);
            NavalInitiativeGuardModel.FlushDaily();
            WarAiLog.EndDaySummary();
            WarAiLog.Flush();
        }
    }
}
