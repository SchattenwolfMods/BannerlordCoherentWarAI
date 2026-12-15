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
        /// <param name="threat">Threat used for the exposure, read from the daily map (0 when unknown).</param>
        public static int DrillXp(Settlement settlement, out float gatewayScore, out float threat, TroopRoster roster = null)
        {
            gatewayScore = 0f;
            threat = 0f;
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableBorderDrill || settings.BorderDrillMaxXp <= 0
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

            // Read from the daily map: never measured here, this path is asked often.
            threat = BorderDrillBehavior.GetThreat(settlement);

            // "Cannot pay" rule: an owner clan below the gold threshold cannot pay the surcharged
            // wage, so it gets no drill. Under a wage limit the garrison drills only as hard as the
            // limit allows - cost and benefit share both conditions.
            Clan clan = settlement.OwnerClan;
            bool ownerCanPay = clan != null
                && (clan == Clan.PlayerClan
                    ? GarrisonDrillPlanner.OwnerCanPay(true, clan.Gold, false)
                    : BorderDrillBehavior.IsPayingClan(clan));

            int xp = GarrisonDrillPlanner.DrillXp(true, true, gatewayScore, threat, ownerCanPay, settings.BorderDrillMaxXp);
            return xp > 0 ? AffordableXp(settlement, xp, settings, roster) : 0;
        }

        // HasLimitedWage / PaymentLimit read only the limit, never TotalWage. The base wage comes
        // from the wage model below ours, so this cannot recurse into our own GetTotalWage.
        private static int AffordableXp(Settlement settlement, int xp, CoherentWarAISettings settings, TroopRoster roster)
        {
            MobileParty garrison = settlement.Town.GarrisonParty;
            if (garrison == null || !garrison.HasLimitedWage())
            {
                return xp;
            }
            CoherentPartyWageModel model = CoherentPartyWageModel.Instance;
            if (model == null || !model.TryBaseWage(garrison, roster, out float baseResult, out float baseNumber))
            {
                return xp;
            }
            return GarrisonDrillPlanner.LargestXpWithinLimit(garrison.PaymentLimit,
                baseResult, baseNumber, xp, settings.BorderDrillWagePerXp);
        }
    }
}
