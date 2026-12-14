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
    }
}
