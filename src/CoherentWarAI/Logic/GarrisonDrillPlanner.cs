using System;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Engine-free border drill (slice G2): garrisons on a front that is actually at
    /// war train harder than interior ones, and the owner pays for it through the
    /// garrison wage, so cost and benefit hang on the same condition.
    /// </summary>
    public static class GarrisonDrillPlanner
    {
        /// <summary>Default maximum drill XP per man and day (vanilla castle training fields give 3 to 5).</summary>
        public const int DefaultMaxXp = 10;

        /// <summary>Wage surcharge per drill XP point: 10 XP cost +30 % garrison wage.</summary>
        public const float DefaultWagePerXp = 0.03f;

        /// <summary>Exposure of a quiet plain border: 20 % of the maximum.</summary>
        public const float BaseExposure = 0.2f;

        /// <summary>Share of the exposure a perfect gateway adds.</summary>
        public const float GatewayExposure = 0.4f;

        /// <summary>Share of the exposure a fully threatened fief adds.</summary>
        public const float ThreatExposure = 0.4f;

        /// <summary>Gateway score from which the gateway share is full; observed scores top out near 0.44.</summary>
        public const float GatewayFullScore = 0.40f;

        /// <summary>
        /// Clan gold an AI owner needs before the drill applies. Vanilla
        /// (DefaultClanFinanceModel.AddPartyExpense) stops paying AI garrisons once the clan
        /// has under 8000 gold, and unpaid garrisons desert; 10000 leaves a margin.
        /// </summary>
        public const int AiClanMinGold = 10000;

        /// <summary>
        /// Gold below which an AI clan that is already drilling stops. Lower than
        /// <see cref="AiClanMinGold"/>, because the surcharge itself drains the purse and the
        /// drill would otherwise flip on and off; still above vanilla's 8000.
        /// </summary>
        public const int AiClanStopGold = 9000;

        /// <summary>
        /// Whether the owner clan can carry the surcharged wage. Player: any gold. AI: from
        /// <see cref="AiClanMinGold"/>, and once drilling down to <see cref="AiClanStopGold"/>.
        /// </summary>
        public static bool OwnerCanPay(bool ownerIsPlayerClan, int clanGold, bool wasPaying)
        {
            if (ownerIsPlayerClan)
            {
                return clanGold > 0;
            }
            return clanGold >= (wasPaying ? AiClanStopGold : AiClanMinGold);
        }

        /// <summary>
        /// Daily XP per man for one fortification. Zero for interior fiefs, without war
        /// against a neighbour, or when the owner cannot pay the wage. Otherwise
        /// maxXp * exposure, where exposure is 0.2 at a quiet plain border, plus up to 0.4 for
        /// the gateway value (full from 0.40) and up to 0.4 for the threat; rounded away from
        /// zero, at least 1.
        /// </summary>
        /// <param name="threat01">Fief threat, 1 under siege, otherwise 0..1 (see PosturePlanner.FiefThreat).</param>
        public static int DrillXp(bool isBorder, bool facesEnemyAtWar, float gatewayScore01, float threat01,
            bool ownerCanPay, int maxXp)
        {
            if (!isBorder || !facesEnemyAtWar || !ownerCanPay || maxXp <= 0)
            {
                return 0;
            }

            float exposure = BaseExposure
                + GatewayExposure * Clamp01(gatewayScore01 / GatewayFullScore)
                + ThreatExposure * Clamp01(threat01);
            int xp = (int)Math.Round(maxXp * exposure, MidpointRounding.AwayFromZero);
            return Math.Max(1, xp);
        }

        private static float Clamp01(float value)
        {
            return float.IsNaN(value) ? 0f : Math.Max(0f, Math.Min(1f, value));
        }

        /// <summary>
        /// Whether the garrison wage including the drill surcharge stays within the wage limit
        /// of the garrison (always true without a limit). The base wage is the wage without
        /// our surcharge; the total is truncated to whole gold like the vanilla wage.
        /// <c>ExplainedNumber.AddFactor</c> adds the factor to the sum of factors, which multiplies the
        /// <c>BaseNumber</c> (not the result), so the surcharge is <c>baseNumber * factor</c> on top of
        /// the result of the model below ours.
        /// </summary>
        /// <param name="baseResult">ResultNumber of the wage from the model below ours.</param>
        /// <param name="baseNumber">BaseNumber of that explained number (what a new factor multiplies).</param>
        public static bool WageWithinLimit(bool hasWageLimit, int wageLimit, float baseResult, float baseNumber, int drillXp, float perXpShare)
        {
            if (!hasWageLimit)
            {
                return true;
            }
            float result = float.IsNaN(baseResult) || float.IsInfinity(baseResult) ? 0f : Math.Max(0f, baseResult);
            float number = float.IsNaN(baseNumber) || float.IsInfinity(baseNumber) ? 0f : Math.Max(0f, baseNumber);
            float total = result + number * WageSurchargeFactor(drillXp, perXpShare);
            return Math.Floor(total) <= wageLimit;
        }

        /// <summary>
        /// The most drill XP up to <paramref name="drillXp"/> whose surcharged wage stays within the
        /// share of the wage limit the drill may use; 0 when not even 1 XP fits. Reducing instead
        /// of dropping the drill keeps the most threatened fief from training less than a quiet one.
        /// Only half of the room between base wage and limit is used: vanilla recruits garrison
        /// troops from what is left under the limit, so a drill that filled it would stop growth.
        /// </summary>
        public static int LargestXpWithinLimit(int wageLimit, float baseResult, float baseNumber, int drillXp, float perXpShare)
        {
            int xp = Math.Max(0, drillXp);
            float wage = float.IsNaN(baseResult) || float.IsInfinity(baseResult) ? 0f : Math.Max(0f, baseResult);
            int drillLimit = wage >= wageLimit ? wageLimit : (int)(wage + (wageLimit - wage) * 0.5f);
            while (xp > 0 && !WageWithinLimit(true, drillLimit, baseResult, baseNumber, xp, perXpShare))
            {
                xp--;
            }
            return xp;
        }

        /// <summary>Fraction added to the garrison wage for the given drill XP (never negative).</summary>
        public static float WageSurchargeFactor(int drillXp, float perXpShare)
        {
            return Math.Max(0, drillXp) * Math.Max(0f, perXpShare);
        }

        /// <summary>The wage surcharge as a whole percent (for display).</summary>
        public static int WageSurchargePercent(int drillXp, float perXpShare)
        {
            return (int)Math.Round(WageSurchargeFactor(drillXp, perXpShare) * 100f, MidpointRounding.AwayFromZero);
        }
    }
}
