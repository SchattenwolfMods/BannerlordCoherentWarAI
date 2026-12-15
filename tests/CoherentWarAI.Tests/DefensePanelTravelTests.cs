using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class DefensePanelTravelTests
    {
        [Theory]
        [InlineData(120f, 5f, 1f)]
        [InlineData(60f, 5f, 0.5f)]
        [InlineData(0f, 5f, 0f)]
        [InlineData(-3f, 5f, 0f)]
        [InlineData(100f, 0f, 0f)]
        public void TravelDays_DistanceOverSpeedTimes24(float distance, float speed, float expected)
        {
            Assert.Equal(expected, DefensePanelPlanner.TravelDays(distance, speed), 3);
        }
    }
}
