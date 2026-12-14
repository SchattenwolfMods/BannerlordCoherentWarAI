using CoherentWarAI.Behaviors;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace CoherentWarAI.Models
{
    /// <summary>
    /// Engine-side facts for the border drill (slice G2), shared by the XP model and
    /// the wage model so the benefit and its price are computed identically.
    /// </summary>
    internal static class CoherentBorderDrill
    {
        /// <summary>
        /// Drill XP for a fortification, 0 when the feature is off or no drill applies.
        /// </summary>
        /// <param name="gatewayScore">Gateway score used for the exposure (0 when unknown).</param>
        public static int DrillXp(Settlement settlement, out float gatewayScore)
        {
            gatewayScore = 0f;
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableBorderDrill || settings.BorderDrillXp <= 0
                || settlement?.Town == null || !settlement.IsFortification)
            {
                return 0;
            }

            IFaction owner = settlement.MapFaction;
            CoherentGarrisonModel.CountNeighbors(settlement, owner,
                out int foreignNeighbors, out _, out int hostileNeighbors);
            if (foreignNeighbors == 0 || hostileNeighbors == 0)
            {
                return 0;
            }

            gatewayScore = ChokepointMapBehavior.HasComputedScores ? ChokepointMapBehavior.GetGatewayScore(settlement) : 0f;

            // "Empty treasury" rule: a clan without gold cannot pay the surcharged
            // wage, so it gets no drill either - cost and benefit share one condition.
            Clan clan = settlement.OwnerClan;
            bool ownerCanPay = clan != null && clan.Gold > 0;

            return GarrisonDrillPlanner.DrillXp(true, true, gatewayScore, ownerCanPay, settings.BorderDrillXp);
        }
    }
}
