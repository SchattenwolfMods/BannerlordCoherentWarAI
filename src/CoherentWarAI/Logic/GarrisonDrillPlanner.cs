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

        /// <summary>Fraction added to the garrison wage for the given drill XP (never negative).</summary>
        public static float WageSurchargeFactor(int drillXp, float perXpShare)
        {
            return Math.Max(0, drillXp) * Math.Max(0f, perXpShare);
        }
    }
}
