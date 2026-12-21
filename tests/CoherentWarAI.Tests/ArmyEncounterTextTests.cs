using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class ArmyEncounterTextTests
    {
        private static ArmyEncounterParty Army(string name, string type)
        {
            return new ArmyEncounterParty { Name = name, Kingdom = "Southern Empire", Men = 1982, ArmyType = type, Role = "marshal", Doing = "BesiegeSettlement Amitatys" };
        }

        [Fact]
        public void TwoBesiegingArmiesAreNamedWithTheReasonNeitherLooksForAFight()
        {
            string line = ArmyEncounterText.Start(Army("Rhagaea Army", "Besieger"), Army("Amenon Army", "Besieger"), 12.34f, 40f);
            Assert.Equal("Rhagaea Army (Southern Empire, 1982 men, besieger army, marshal, BesiegeSettlement Amitatys) and "
                + "Amenon Army (Southern Empire, 1982 men, besieger army, marshal, BesiegeSettlement Amitatys) 12.3 apart (search radius 40.0); "
                + "neither is a defender army, so vanilla lets neither look for a fight", line);
        }

        [Fact]
        public void ADefenderArmyDropsTheReason()
        {
            Assert.DoesNotContain("neither", ArmyEncounterText.Start(Army("A", "Defender"), Army("B", "Besieger"), 1f, 40f));
        }

        [Theory]
        [InlineData("sep", false, "A and B: passed without battle (closest 3.5, 6 h)")]
        [InlineData("sep", true, "A and B: fought (closest 3.5, 6 h)")]
        [InlineData("gone", false, "A and B: ended without battle, an army was gone (closest 3.5, 6 h)")]
        [InlineData("peace", false, "A and B: ended without battle by peace (closest 3.5, 6 h)")]
        [InlineData("open", false, "A and B: no battle yet, still close at the end of the session (closest 3.5, 6 h)")]
        public void TheEndLineSaysWhatHappened(string end, bool battle, string expected)
        {
            var encounter = new ArmyEncounter { End = end, Battle = battle, MinDistance = 3.5f, DurationHours = 6 };
            Assert.Equal(expected, ArmyEncounterText.End("A", "B", encounter));
        }
    }
}
