using System.Collections.Generic;
using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class PostureCarryOverTests
    {
        private static readonly Dictionary<string, Posture> Yesterday = new Dictionary<string, Posture>
        {
            { "follower", Posture.Aggressive },
            { "gone", Posture.Defensive },
            { "reposted", Posture.Defensive },
            { "neutral", Posture.Neutral }
        };

        [Fact]
        public void KeepsYesterdaysPosture_ForAPartySkippedTodayThatStillQualifies()
        {
            Dictionary<string, Posture> today = new Dictionary<string, Posture>();

            PostureCarryOver.CarryInto(today, Yesterday, key => key == "follower");

            Assert.Equal(Posture.Aggressive, today["follower"]);
        }

        [Fact]
        public void DropsAPartyThatNoLongerQualifies()
        {
            Dictionary<string, Posture> today = new Dictionary<string, Posture>();

            PostureCarryOver.CarryInto(today, Yesterday, key => key != "gone");

            Assert.False(today.ContainsKey("gone"));
        }

        [Fact]
        public void TodaysPostureWins_AndIsNotOfferedToThePredicate()
        {
            Dictionary<string, Posture> today = new Dictionary<string, Posture> { { "reposted", Posture.Aggressive } };
            List<string> asked = new List<string>();

            PostureCarryOver.CarryInto(today, Yesterday, key =>
            {
                asked.Add(key);
                return true;
            });

            Assert.Equal(Posture.Aggressive, today["reposted"]);
            Assert.DoesNotContain("reposted", asked);
        }

        [Fact]
        public void NeverCarriesNeutral()
        {
            Dictionary<string, Posture> today = new Dictionary<string, Posture>();

            PostureCarryOver.CarryInto(today, Yesterday, key => true);

            Assert.False(today.ContainsKey("neutral"));
        }

        [Fact]
        public void OnlyQualifyingEntriesSurvive_SoTheRegistryCannotGrowWithoutBound()
        {
            Dictionary<string, Posture> today = new Dictionary<string, Posture> { { "new", Posture.Defensive } };

            PostureCarryOver.CarryInto(today, Yesterday, key => key == "follower");

            Assert.Equal(
                new Dictionary<string, Posture> { { "new", Posture.Defensive }, { "follower", Posture.Aggressive } },
                today);
        }

        [Fact]
        public void EmptyYesterday_LeavesTodayUnchanged()
        {
            Dictionary<string, Posture> today = new Dictionary<string, Posture> { { "a", Posture.Defensive } };

            PostureCarryOver.CarryInto(today, new Dictionary<string, Posture>(), key => true);

            Assert.Single(today);
            Assert.Equal(Posture.Defensive, today["a"]);
        }
    }
}
