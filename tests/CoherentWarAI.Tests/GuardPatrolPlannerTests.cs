using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class GuardPatrolPlannerTests
    {
        [Theory]
        [InlineData(0.14f, false)]
        [InlineData(0.15f, true)]
        [InlineData(0.5f, true)]
        [InlineData(0.8f, true)]
        [InlineData(0.81f, false)]
        [InlineData(1.0f, false)]
        [InlineData(2.0f, false)]
        public void Dispatch_Band(float threat, bool expected)
        {
            Assert.Equal(expected, GuardPatrolPlanner.ShouldDispatch(true, true, false, threat));
        }

        [Fact]
        public void Dispatch_NeedsToggleNeighbourAndNoSiege()
        {
            Assert.False(GuardPatrolPlanner.ShouldDispatch(false, true, false, 0.5f));
            Assert.False(GuardPatrolPlanner.ShouldDispatch(true, false, false, 0.5f));
            Assert.False(GuardPatrolPlanner.ShouldDispatch(true, true, true, 0.5f));
            Assert.False(GuardPatrolPlanner.ShouldDispatch(true, true, false, float.NaN));
        }

        [Fact]
        public void MinimumCrew_IsLargerOfVanillaAndTargetShare()
        {
            Assert.Equal(25, GuardPatrolPlanner.MinimumCrew(25, 20));   // 60% = 12
            Assert.Equal(180, GuardPatrolPlanner.MinimumCrew(50, 300)); // 60% = 180
            Assert.Equal(50, GuardPatrolPlanner.MinimumCrew(50, 80));   // 60% = 48
        }

        [Fact]
        public void Size_IsMinOfShareAndSurplus()
        {
            // garrison 200, target 300 -> crew 180, surplus 20, share 60 -> 20
            Assert.Equal(20, GuardPatrolPlanner.DetachmentSize(200, 50, 300));
            // garrison 300, target 300 -> surplus 120, share 90 -> 90
            Assert.Equal(90, GuardPatrolPlanner.DetachmentSize(300, 50, 300));
        }

        [Fact]
        public void Size_BelowTwentyIsZero()
        {
            Assert.Equal(0, GuardPatrolPlanner.DetachmentSize(199, 50, 300)); // surplus 19
            Assert.Equal(0, GuardPatrolPlanner.DetachmentSize(60, 25, 40));   // share 18
            Assert.Equal(20, GuardPatrolPlanner.DetachmentSize(67, 25, 40));  // share 20
            Assert.Equal(0, GuardPatrolPlanner.DetachmentSize(0, 25, 40));
            Assert.Equal(0, GuardPatrolPlanner.DetachmentSize(30, 25, 40));
        }

        [Theory]
        [InlineData(0, 2)]
        [InlineData(5, 2)]
        [InlineData(6, 2)]
        [InlineData(9, 3)]
        [InlineData(30, 10)]
        public void RealmCap(int border, int expected)
        {
            Assert.Equal(expected, GuardPatrolPlanner.RealmCap(border));
        }

        [Fact]
        public void Caps_FortressRealmMap()
        {
            Assert.True(GuardPatrolPlanner.CapsAllow(0, 1, 6, 10));
            Assert.False(GuardPatrolPlanner.CapsAllow(1, 0, 6, 0));   // one per fortress
            Assert.False(GuardPatrolPlanner.CapsAllow(0, 2, 6, 0));   // realm cap 2
            Assert.True(GuardPatrolPlanner.CapsAllow(0, 2, 9, 0));    // realm cap 3
            Assert.False(GuardPatrolPlanner.CapsAllow(0, 0, 6, 30));  // map cap
            Assert.True(GuardPatrolPlanner.CapsAllow(0, 0, 6, 29));
        }

        private static GuardPatrolDecision Eval(float hours = 5, float threat = 0.4f, int cur = 100,
            int start = 100, bool besieged = false, bool lost = false, bool other = true)
        {
            return GuardPatrolPlanner.Evaluate(hours, threat, cur, start, besieged, lost, other);
        }

        [Fact]
        public void Evaluate_KeepsPatrolling()
        {
            var d = Eval();
            Assert.Equal(GuardPatrolEndReason.None, d.Reason);
            Assert.Equal(GuardPatrolDestination.None, d.Destination);
        }

        [Fact]
        public void Evaluate_TimeUp()
        {
            Assert.Equal(GuardPatrolEndReason.None, Eval(hours: 23.9f).Reason);
            var d = Eval(hours: 24f);
            Assert.Equal(GuardPatrolEndReason.TimeUp, d.Reason);
            Assert.Equal(GuardPatrolDestination.Home, d.Destination);
        }

        [Fact]
        public void Evaluate_ThreatGone()
        {
            Assert.Equal(GuardPatrolEndReason.None, Eval(threat: 0.05f).Reason);
            var d = Eval(threat: 0.049f);
            Assert.Equal(GuardPatrolEndReason.ThreatGone, d.Reason);
            Assert.Equal(GuardPatrolDestination.Home, d.Destination);
        }

        [Fact]
        public void Evaluate_Weakened()
        {
            Assert.Equal(GuardPatrolEndReason.None, Eval(cur: 50).Reason);
            var d = Eval(cur: 49);
            Assert.Equal(GuardPatrolEndReason.Weakened, d.Reason);
            Assert.Equal(GuardPatrolDestination.Home, d.Destination);
        }

        [Fact]
        public void Evaluate_HomeBesieged_GoesToNearestOwn()
        {
            var d = Eval(besieged: true);
            Assert.Equal(GuardPatrolEndReason.HomeBesieged, d.Reason);
            Assert.Equal(GuardPatrolDestination.NearestOwnFortress, d.Destination);
        }

        [Fact]
        public void Evaluate_HomeBesiegedWithoutOtherFortress_KeepsPatrolling()
        {
            Assert.Equal(GuardPatrolEndReason.None, Eval(besieged: true, other: false).Reason);
        }

        [Fact]
        public void Evaluate_HomeLost()
        {
            var d = Eval(lost: true);
            Assert.Equal(GuardPatrolEndReason.HomeLost, d.Reason);
            Assert.Equal(GuardPatrolDestination.NearestOwnFortress, d.Destination);
        }

        [Fact]
        public void Evaluate_RealmHasNoFortress_Disbands()
        {
            var d = Eval(lost: true, other: false);
            Assert.Equal(GuardPatrolEndReason.RealmHasNoFortress, d.Reason);
            Assert.Equal(GuardPatrolDestination.Disband, d.Destination);
        }

        [Fact]
        public void Evaluate_SiegeBeatsTimeUp()
        {
            var d = Eval(hours: 30, besieged: true);
            Assert.Equal(GuardPatrolEndReason.HomeBesieged, d.Reason);
        }

        [Fact]
        public void Evaluate_BesiegedWithoutAlternative_NeverDisbands()
        {
            foreach (float hours in new[] { 5f, 24f, 40f })
            {
                var d = GuardPatrolPlanner.Evaluate(hours, 0.4f, 100, 100, true, false, false, realmOwnsAnyFortress: true);
                Assert.NotEqual(GuardPatrolDestination.Disband, d.Destination);
                Assert.NotEqual(GuardPatrolDestination.NearestOwnFortress, d.Destination);
            }
        }

        [Fact]
        public void Evaluate_HomeLostOthersAllBesieged_DoesNotDisband()
        {
            var d = GuardPatrolPlanner.Evaluate(5, 0.4f, 100, 100, false, true, false, realmOwnsAnyFortress: true);
            Assert.Equal(GuardPatrolEndReason.HomeLost, d.Reason);
            Assert.Equal(GuardPatrolDestination.None, d.Destination);
        }

        [Fact]
        public void NormalizeBand_InvertedFallsBackToDefaults()
        {
            Assert.False(GuardPatrolPlanner.NormalizeBand(0.9f, 0.2f, out float lo, out float hi));
            Assert.Equal(GuardPatrolPlanner.DefaultBandLow, lo);
            Assert.Equal(GuardPatrolPlanner.DefaultBandHigh, hi);
            Assert.True(GuardPatrolPlanner.NormalizeBand(0.2f, 0.2f, out lo, out hi));
            Assert.Equal(0.2f, lo);
        }

        [Fact]
        public void MaxTakeWhileDetachmentOut_StopsAtMinimumCrew()
        {
            Assert.Equal(30, GuardPatrolPlanner.MaxTakeWhileDetachmentOut(130, 100));
            Assert.Equal(0, GuardPatrolPlanner.MaxTakeWhileDetachmentOut(100, 100));
            Assert.Equal(0, GuardPatrolPlanner.MaxTakeWhileDetachmentOut(60, 100));
        }
    }
}
