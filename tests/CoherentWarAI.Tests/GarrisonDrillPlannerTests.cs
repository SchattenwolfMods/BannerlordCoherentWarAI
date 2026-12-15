using System.Linq;
using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class GarrisonDrillPlannerTests
    {
        private const int Max = GarrisonDrillPlanner.DefaultMaxXp;

        private static int Xp(float gateway, float threat, int max = Max)
        {
            return GarrisonDrillPlanner.DrillXp(true, true, gateway, threat, true, max);
        }

        [Fact]
        public void Interior_GetsNoDrill()
        {
            Assert.Equal(0, GarrisonDrillPlanner.DrillXp(false, true, 1f, 1f, true, Max));
        }

        [Fact]
        public void PeaceOnTheBorder_GetsNoDrill()
        {
            Assert.Equal(0, GarrisonDrillPlanner.DrillXp(true, false, 1f, 1f, true, Max));
        }

        [Fact]
        public void OwnerWhoCannotPay_GetsNoDrill()
        {
            Assert.Equal(0, GarrisonDrillPlanner.DrillXp(true, true, 1f, 1f, false, Max));
        }

        [Theory]
        [InlineData(0f, 0f, 2)]      // quiet plain border
        [InlineData(0.40f, 0f, 6)]   // quiet gateway
        [InlineData(0f, 1f, 6)]      // fully threatened plain border
        [InlineData(0.40f, 1f, 10)]  // both
        public void DefaultScale_HitsTheDesignedAnchors(float gateway, float threat, int expected)
        {
            Assert.Equal(expected, Xp(gateway, threat));
        }

        [Fact]
        public void ObservedGatewayValues_GiveDistinctGrowingXp()
        {
            int[] xp = new[] { 0.00f, 0.13f, 0.22f, 0.34f, 0.44f }.Select(g => Xp(g, 0f)).ToArray();

            Assert.Equal(new[] { 2, 3, 4, 5, 6 }, xp);
        }

        [Fact]
        public void Xp_IsMonotonicInGatewayAndThreat()
        {
            for (int t = 0; t <= 10; t++)
            {
                int previous = 0;
                for (int g = 0; g <= 50; g++)
                {
                    int xp = Xp(g / 100f, t / 10f);
                    Assert.True(xp >= previous);
                    previous = xp;
                }
            }
            for (int g = 0; g <= 10; g++)
            {
                int previous = 0;
                for (int t = 0; t <= 20; t++)
                {
                    int xp = Xp(g / 25f, t / 20f);
                    Assert.True(xp >= previous);
                    previous = xp;
                }
            }
        }

        [Theory]
        [InlineData(-5f, -5f, 2)]                 // both clamp to 0
        [InlineData(5f, 5f, 10)]                  // both clamp to 1
        [InlineData(float.NaN, float.NaN, 2)]     // NaN counts as 0
        [InlineData(float.PositiveInfinity, 0f, 6)]
        [InlineData(float.NegativeInfinity, 0f, 2)]
        public void OutOfRangeInputs_AreClamped(float gateway, float threat, int expected)
        {
            Assert.Equal(expected, Xp(gateway, threat));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-2)]
        public void SettingZeroOrNegative_SwitchesTheDrillOff(int setting)
        {
            Assert.Equal(0, Xp(1f, 1f, setting));
        }

        [Fact]
        public void SmallSetting_StillGivesAtLeastOneXp()
        {
            Assert.Equal(1, Xp(0f, 0f, 1));   // 0.2 rounds to 0, lifted to 1
        }

        [Theory]
        [InlineData(true, 1, false, true)]
        [InlineData(true, 0, false, false)]
        [InlineData(true, -50, true, false)]
        [InlineData(false, 9999, false, false)]
        [InlineData(false, 10000, false, true)]
        [InlineData(false, 250000, false, true)]
        [InlineData(false, 9999, true, true)]    // already drilling: holds down to 9000
        [InlineData(false, 9000, true, true)]
        [InlineData(false, 8999, true, false)]
        public void OwnerCanPay_PlayerNeedsGold_AiNeedsTheMargin(bool player, int gold, bool wasPaying, bool expected)
        {
            Assert.Equal(expected, GarrisonDrillPlanner.OwnerCanPay(player, gold, wasPaying));
        }

        [Fact]
        public void DefaultSurcharge_IsAtMostThirtyPercent()
        {
            for (int g = 0; g <= 50; g++)
            {
                for (int t = 0; t <= 10; t++)
                {
                    int xp = Xp(g / 100f, t / 10f);
                    Assert.True(GarrisonDrillPlanner.WageSurchargeFactor(xp, GarrisonDrillPlanner.DefaultWagePerXp) <= 0.30f + 1e-4f);
                }
            }
            Assert.Equal(30, GarrisonDrillPlanner.WageSurchargePercent(10, GarrisonDrillPlanner.DefaultWagePerXp));
            Assert.Equal(18, GarrisonDrillPlanner.WageSurchargePercent(6, GarrisonDrillPlanner.DefaultWagePerXp));
        }

        [Theory]
        [InlineData(3, 0.10f, 0.30f)]
        [InlineData(0, 0.10f, 0f)]
        [InlineData(2, 0.25f, 0.5f)]
        [InlineData(-3, 0.10f, 0f)]
        [InlineData(3, -0.10f, 0f)]
        public void WageSurcharge_IsLinearAndNeverNegative(int xp, float share, float expected)
        {
            Assert.Equal(expected, GarrisonDrillPlanner.WageSurchargeFactor(xp, share), 4);
        }

        [Theory]
        [InlineData(false, 0, 1000f, 1000f, 3, 0.10f, true)]   // no limit: always affordable
        [InlineData(true, 130, 100f, 100f, 3, 0.10f, true)]   // 100 * 1.3 = 130 fits exactly
        [InlineData(true, 129, 100f, 100f, 3, 0.10f, false)]  // one gold short
        [InlineData(true, 120, 100f, 100f, 0, 0.10f, true)]   // no drill, base wage alone fits
        [InlineData(true, 99, 100f, 100f, 0, 0.10f, false)]   // base wage alone already over the limit
        [InlineData(true, 100, 100f, 100f, 1, 0.005f, true)]  // 100.5 truncates to 100 like the vanilla wage
        [InlineData(true, 100, float.NaN, float.NaN, 3, 0.10f, true)]
        [InlineData(true, 110, 80f, 100f, 3, 0.10f, true)]    // result 80 (base 100, -20%): surcharge is 30 of the BaseNumber
        [InlineData(true, 109, 80f, 100f, 3, 0.10f, false)]
        public void WageWithinLimit_ChecksBaseWagePlusSurcharge(bool hasLimit, int limit, float baseResult, float baseNumber, int xp, float share, bool expected)
        {
            Assert.Equal(expected, GarrisonDrillPlanner.WageWithinLimit(hasLimit, limit, baseResult, baseNumber, xp, share));
        }

        [Theory]
        [InlineData(162, 10)]  // half of the room of 62 is 31: 10 XP cost 30
        [InlineData(158, 9)]   // 29: one XP less, not none
        [InlineData(114, 2)]   // 7: 2 XP cost 6
        [InlineData(104, 0)]   // 2: not even 1 XP (3) fits
        [InlineData(100, 0)]   // no room at all
        [InlineData(90, 0)]    // base wage alone already over the limit
        public void WageLimit_ReducesTheDrillInsteadOfDroppingIt(int limit, int expected)
        {
            Assert.Equal(expected, GarrisonDrillPlanner.LargestXpWithinLimit(limit, 100f, 100f, 10, 0.03f));
        }
    }
}
