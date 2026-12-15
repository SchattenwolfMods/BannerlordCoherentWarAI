using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class GarrisonDrillPlannerTests
    {
        [Fact]
        public void Interior_GetsNoDrill()
        {
            Assert.Equal(0, GarrisonDrillPlanner.DrillXp(false, true, 1f, true, 3));
        }

        [Fact]
        public void PeaceOnTheBorder_GetsNoDrill()
        {
            Assert.Equal(0, GarrisonDrillPlanner.DrillXp(true, false, 1f, true, 3));
        }

        [Fact]
        public void OwnerWhoCannotPay_GetsNoDrill()
        {
            Assert.Equal(0, GarrisonDrillPlanner.DrillXp(true, true, 1f, false, 3));
        }

        [Theory]
        [InlineData(0f, 3, 2)]     // exposure 0.5 -> 1.5 rounds away from zero
        [InlineData(1f, 3, 3)]     // exposure 1
        [InlineData(0.5f, 3, 2)]   // 2.25 -> 2
        [InlineData(1f, 0, 0)]     // setting off
        [InlineData(1f, -2, 0)]    // negative setting
        [InlineData(-5f, 3, 2)]    // score clamps to 0
        [InlineData(5f, 3, 3)]     // score clamps to 1
        [InlineData(float.NaN, 3, 2)]
        [InlineData(1f, 8, 8)]
        public void Border_AtWar_ScalesWithGateway(float gateway, int setting, int expected)
        {
            Assert.Equal(expected, GarrisonDrillPlanner.DrillXp(true, true, gateway, true, setting));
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
    }
}
