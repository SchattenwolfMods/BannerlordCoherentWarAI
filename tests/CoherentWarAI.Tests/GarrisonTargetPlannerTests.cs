using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class GarrisonTargetPlannerTests
    {
        [Fact]
        public void TargetStrength_is_ideal_times_multiplier()
        {
            Assert.Equal(300f, GarrisonTargetPlanner.TargetStrength(150f, 2f), 3);
        }

        [Theory]
        [InlineData(-5f, 2f)]
        [InlineData(100f, -1f)]
        public void TargetStrength_never_negative(float ideal, float multiplier)
        {
            Assert.Equal(0f, GarrisonTargetPlanner.TargetStrength(ideal, multiplier));
        }

        [Fact]
        public void TargetMen_uses_strength_per_man()
        {
            // 200 men worth 400 strength = 2 per man; target 600 strength = 300 men.
            Assert.Equal(300, GarrisonTargetPlanner.TargetMen(600f, 400f, 200));
        }

        [Theory]
        [InlineData(600f, 400f, 0)]
        [InlineData(600f, 0f, 100)]
        [InlineData(0f, 400f, 100)]
        public void TargetMen_zero_without_a_ratio(float target, float strength, int men)
        {
            Assert.Equal(0, GarrisonTargetPlanner.TargetMen(target, strength, men));
        }

        [Fact]
        public void Heavily_reinforced_gateway_at_target_still_patrols()
        {
            // Multiplier 2, garrison exactly at its target of 200 men. The old target
            // (current crew x multiplier = 400) put the minimum crew (60 % = 240) above
            // the whole garrison, so nothing was ever dispatched.
            int men = 200;
            float strength = 400f;
            float target = GarrisonTargetPlanner.TargetStrength(400f, 1f); // vanilla ideal 400 at multiplier 1 is the garrison itself
            int targetMen = GarrisonTargetPlanner.TargetMen(target * 1f, strength, men);
            Assert.Equal(200, targetMen);

            int size = GuardPatrolPlanner.DetachmentSize(men, GuardPatrolPlanner.VanillaMinimumCastle, targetMen);
            Assert.True(size > 0);
            Assert.Equal(60, size); // 30 % share; surplus 200 - 120 = 80 is larger
        }

        [Fact]
        public void Old_formula_blocked_the_same_case()
        {
            int men = 200;
            int oldTarget = GarrisonPlanner.ScaleTroopCount(men, 2f);
            Assert.Equal(0, GuardPatrolPlanner.DetachmentSize(men, GuardPatrolPlanner.VanillaMinimumCastle, oldTarget));
        }

        [Fact]
        public void Garrison_below_minimum_crew_does_not_dispatch()
        {
            // Target 400 men, garrison 200: minimum crew 240 exceeds it.
            Assert.Equal(0, GuardPatrolPlanner.DetachmentSize(200, GuardPatrolPlanner.VanillaMinimumCastle, 400));
        }
    }
}
