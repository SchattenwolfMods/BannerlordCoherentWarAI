using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class LogDigestTests
    {
        [Fact]
        public void NewDigest_IsEmpty_AndHasNoLines()
        {
            var digest = new LogDigest();
            Assert.True(digest.IsEmpty);
            Assert.Empty(digest.Lines());
        }

        [Fact]
        public void AnyEntry_MakesItNonEmpty_AndClearEmptiesItAgain()
        {
            var digest = new LogDigest();
            digest.AddPatrolDispatched();
            Assert.False(digest.IsEmpty);
            digest.Clear();
            Assert.True(digest.IsEmpty);
            Assert.Empty(digest.Lines());
        }

        [Fact]
        public void Posture_AveragesPerRealm_AndKeepsLatestWarCount()
        {
            var digest = new LogDigest();
            digest.AddPosture("Vlandia", 10, 1, 0.20f, 2, 8);
            digest.AddPosture("Vlandia", 12, 3, 0.40f, 4, 8);
            digest.AddPosture("Battania", 4, 1, 0.0f, 1, 3);

            List<string> lines = digest.Lines();
            Assert.Equal(2, lines.Count);
            Assert.Equal("posture Vlandia: 11.0 parties, 3 war(s), 30% threatened, 3.0 may attack, 8.0 defend (average of 2 day(s))", lines[0]);
            Assert.StartsWith("posture Battania: 4.0 parties, 1 war(s), 0% threatened", lines[1]);
        }

        [Fact]
        public void Effect_ReportsSharesOverAllScoredTargets()
        {
            var digest = new LogDigest();
            digest.AddEffectDay(100, 10, 20, 30, 5, 2, 1);
            digest.AddEffectDay(100, 30, 20, 50, 5, 0, 3);

            List<string> lines = digest.Lines();
            Assert.Equal(2, lines.Count);
            Assert.Equal("effect: 200 offensive targets scored over 2 day(s); 20% at the score floor, 20% overkill-damped, 40% less than certain", lines[0]);
            Assert.Equal("effect: pursuit held 10, commitments rescued 2, defenders vanilla overlooked 4", lines[1]);
        }

        [Fact]
        public void Effect_WithNothingScored_DoesNotDivideByZero()
        {
            var digest = new LogDigest();
            digest.AddEffectDay(0, 0, 0, 0, 0, 0, 0);
            Assert.Contains("0 offensive targets scored over 1 day(s); 0% at the score floor", digest.Lines()[0]);
        }

        [Fact]
        public void Drill_CountsDistinctFiefs_AverageMaxAndGatewayZeroShare()
        {
            var digest = new LogDigest();
            digest.AddDrill("Tyal", 20, 0.0f);
            digest.AddDrill("Tyal", 30, 0.5f);
            digest.AddDrill("Sanala", 40, 1.0f);
            digest.AddDrill("Sanala", 10, 0.5f);

            Assert.Equal(
                new[] { "drill: 4 grants at 2 fief(s), XP average 25.0 max 40, gateway average 0.50, 25% at gateway 0" },
                digest.Lines().ToArray());
        }

        [Fact]
        public void NavalPatrol_CountsOrdersDistinctLordsAndDropsByReason()
        {
            var digest = new LogDigest();
            digest.AddNavalOrder("Lord A");
            digest.AddNavalOrder("Lord A");
            digest.AddNavalOrder("Lord B");
            digest.AddNavalDrop("NoRoute");
            digest.AddNavalDrop("LeadsArmy");
            digest.AddNavalDrop("NoRoute");

            Assert.Equal(
                new[] { "naval patrol: 3 order(s) to 2 lord(s); dropped: LeadsArmy 1, NoRoute 2" },
                digest.Lines().ToArray());
        }

        [Fact]
        public void NavalPatrol_WithoutDrops_SaysNone()
        {
            var digest = new LogDigest();
            digest.AddNavalOrder("Lord A");
            Assert.Equal("naval patrol: 1 order(s) to 1 lord(s); dropped: none", digest.Lines()[0]);
        }

        [Fact]
        public void GuardPatrols_CountEveryStepAndEndingsByReason()
        {
            var digest = new LogDigest();
            digest.AddPatrolDispatched();
            digest.AddPatrolDispatched();
            digest.AddPatrolEngagement();
            digest.AddPatrolMerged(18);
            digest.AddPatrolMerged(12);
            digest.AddPatrolEnded("Timeout");
            digest.AddPatrolEnded("Timeout");
            digest.AddPatrolEnded("Siege");

            Assert.Equal(
                new[] { "guard patrols: 2 dispatched, 1 engagement(s), 2 merged (30 men back); ended: Siege 1, Timeout 2" },
                digest.Lines().ToArray());
        }

        [Fact]
        public void Lines_AreInvariantCulture_UnderGermanCurrentCulture()
        {
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var digest = new LogDigest();
                digest.AddPosture("Vlandia", 10, 1, 0.255f, 2, 8);
                digest.AddEffectDay(3, 1, 1, 1, 0, 0, 0);
                digest.AddDrill("Tyal", 25, 0.75f);

                List<string> lines = digest.Lines();
                Assert.Contains("10.0 parties", lines[0]);
                Assert.Contains("2.0 may attack", lines[0]);
                Assert.Contains("gateway average 0.75", lines[lines.Count - 1]);
                foreach (string line in lines)
                {
                    Assert.DoesNotContain(",", line.Replace(", ", string.Empty));
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }
    }
}
