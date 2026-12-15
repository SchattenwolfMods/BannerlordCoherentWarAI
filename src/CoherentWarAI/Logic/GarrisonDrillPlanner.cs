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
        public const int DefaultDrillXp = 3;

        /// <summary>Wage surcharge per drill XP point: 3 XP cost +30 % garrison wage.</summary>
        public const float DefaultWageSharePerXp = 0.10f;

        /// <summary>
        /// Extra daily troop XP for one fortification. Zero for interior fiefs, without
        /// war against a neighbour, or when the owner cannot pay the wage. Otherwise
        /// the setting scaled by exposure: half at a plain border, full at a perfect
        /// gateway.
        /// </summary>
        public static int DrillXp(bool isBorder, bool facesEnemyAtWar, float gatewayScore01,
            bool ownerCanPay, int drillXpSetting)
        {
            if (!isBorder || !facesEnemyAtWar || !ownerCanPay || drillXpSetting <= 0)
            {
                return 0;
            }

            float gateway = float.IsNaN(gatewayScore01) ? 0f : Math.Max(0f, Math.Min(1f, gatewayScore01));
            float exposure = 0.5f + 0.5f * gateway;
            return (int)Math.Round(drillXpSetting * exposure, MidpointRounding.AwayFromZero);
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

        /// <summary>Fraction added to the garrison wage for the given drill XP (never negative).</summary>
        public static float WageSurchargeFactor(int drillXp, float perXpShare)
        {
            return Math.Max(0, drillXp) * Math.Max(0f, perXpShare);
        }
    }
}
