using CoherentWarAI.Behaviors;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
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
        public static int DrillXp(Settlement settlement, out float gatewayScore, TroopRoster roster = null)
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

            // "Cannot pay" rule: a clan without gold cannot pay the surcharged wage, and a
            // garrison whose wage limit the surcharged wage would exceed cannot either, so
            // it gets no drill - cost and benefit share this one condition.
            Clan clan = settlement.OwnerClan;
            bool ownerCanPay = clan != null && clan.Gold > 0;

            int xp = GarrisonDrillPlanner.DrillXp(true, true, gatewayScore, ownerCanPay, settings.BorderDrillXp);
            if (xp > 0 && !WageFitsLimit(settlement, xp, settings, roster))
            {
                return 0;
            }
            return xp;
        }

        // HasLimitedWage / PaymentLimit read only the limit, never TotalWage. The base wage comes
        // from the wage model below ours, so this cannot recurse into our own GetTotalWage.
        private static bool WageFitsLimit(Settlement settlement, int xp, CoherentWarAISettings settings, TroopRoster roster)
        {
            MobileParty garrison = settlement.Town.GarrisonParty;
            if (garrison == null || !garrison.HasLimitedWage())
            {
                return true;
            }
            CoherentPartyWageModel model = CoherentPartyWageModel.Instance;
            if (model == null || !model.TryBaseWage(garrison, roster, out float baseResult, out float baseNumber))
            {
                return true;
            }
            return GarrisonDrillPlanner.WageWithinLimit(true, garrison.PaymentLimit,
                baseResult, baseNumber, xp, settings.BorderDrillWageSharePerXp);
        }
    }
}
