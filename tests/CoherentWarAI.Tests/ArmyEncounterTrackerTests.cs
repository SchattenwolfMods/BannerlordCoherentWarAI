using System.Collections.Generic;
using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    /// <summary>Episode logic of the army-pass telemetry (T-0632): start, end hysteresis, minimum, battle flag, open end.</summary>
    public class ArmyEncounterTrackerTests
    {
        private const float R = 100f;

        private static ArmyEncounterSample S(string id, string kingdom, float x, float y = 0f)
        {
            return new ArmyEncounterSample { Id = id, Kingdom = kingdom, X = x, Y = y, ArmyType = "Besieger", Behavior = "BesiegeSettlement", Men = 300 };
        }

        private static ArmyEncounterTracker WarAB()
        {
            return new ArmyEncounterTracker((a, b) => (a == "a" && b == "b") || (a == "b" && b == "a"));
        }

        private static List<ArmyEncounter> Tick(ArmyEncounterTracker t, double hour, float distance)
        {
            return t.Update(hour, new[] { S("A@1", "a", 0f), S("B@2", "b", distance) }, R);
        }

        [Fact]
        public void No_start_for_allies_or_far_pairs()
        {
            var allies = new ArmyEncounterTracker((a, b) => false);
            allies.Update(0, new[] { S("A@1", "a", 0f), S("B@2", "b", 10f) }, R);
            Assert.Equal(0, allies.OpenCount);

            var t = WarAB();
            Tick(t, 0, 100f); // exactly R is not below R
            Tick(t, 1, 500f);
            Assert.Equal(0, t.OpenCount);
            Assert.Empty(t.Flush(2));
        }

        [Fact]
        public void No_start_while_an_army_is_sheltered_in_a_fortification_or_at_sea()
        {
            var t = WarAB();
            ArmyEncounterSample inTown = S("B@2", "b", 10f);
            inTown.Sheltered = true;
            t.Update(0, new[] { S("A@1", "a", 0f), inTown }, R);
            Assert.Equal(0, t.OpenCount);

            t.Update(1, new[] { S("A@1", "a", 0f), S("B@2", "b", 10f) }, R);
            Assert.Equal(1, t.OpenCount);
        }

        [Fact]
        public void A_battle_marked_after_the_episode_closed_changes_nothing()
        {
            var t = WarAB();
            Tick(t, 0, 10f);
            var ended = t.Update(1, new[] { S("A@1", "a", 0f) }, R);
            t.MarkBattle("A@1", "B@2");
            Assert.Single(ended);
            Assert.Equal("gone", ended[0].End);
            Assert.False(ended[0].Battle);
        }

        [Fact]
        public void No_start_inside_one_kingdom()
        {
            var t = new ArmyEncounterTracker((a, b) => true);
            t.Update(0, new[] { S("A@1", "a", 0f), S("A2@1", "a", 10f) }, R);
            Assert.Equal(0, t.OpenCount);
        }

        [Fact]
        public void Started_lists_only_the_encounters_that_begin_in_this_sample()
        {
            var t = WarAB();
            Tick(t, 0, 500f);
            Assert.Empty(t.Started);
            Tick(t, 1, 40f);
            Assert.Single(t.Started);
            Assert.Equal(40f, t.Started[0].MinDistance);
            Tick(t, 2, 40f);
            Assert.Empty(t.Started);
        }

        [Fact]
        public void Starts_below_radius_and_records_start_values()
        {
            var t = WarAB();
            Tick(t, 5, 99f);
            Assert.Equal(1, t.OpenCount);
            ArmyEncounter ep = t.Flush(6)[0];
            Assert.Equal(5, ep.StartHour);
            Assert.Equal("A@1", ep.IdA);
            Assert.Equal("B@2", ep.IdB);
            Assert.Equal("a", ep.KingdomA);
            Assert.Equal("Besieger", ep.TypeA);
            Assert.Equal("BesiegeSettlement", ep.BehaviorB);
            Assert.Equal(300, ep.MenB);
            Assert.Equal(R, ep.Radius);
        }

        [Fact]
        public void Hysteresis_keeps_the_episode_through_a_short_gap_and_a_return()
        {
            var t = WarAB();
            Tick(t, 0, 50f);
            for (int h = 1; h <= 11; h++)
            {
                Assert.Empty(Tick(t, h, 200f)); // above 1.25 x R for 11 hours
            }

            Assert.Empty(Tick(t, 12, 120f)); // inside 1.25 x R: counts as near again
            for (int h = 13; h <= 23; h++)
            {
                Assert.Empty(Tick(t, h, 200f));
            }

            List<ArmyEncounter> done = Tick(t, 24, 200f);
            Assert.Single(done);
            Assert.Equal("sep", done[0].End);
            Assert.False(done[0].Open);
            Assert.Equal(12, done[0].DurationHours);
            Assert.Equal(0, t.OpenCount);
        }

        [Fact]
        public void Ends_after_twelve_hours_apart_and_a_new_pass_is_a_new_episode()
        {
            var t = WarAB();
            Tick(t, 0, 50f);
            Tick(t, 1, 60f);
            Assert.Empty(Tick(t, 12, 300f));
            Assert.Single(Tick(t, 13, 300f));
            Tick(t, 14, 40f);
            Assert.Equal(1, t.OpenCount);
        }

        [Fact]
        public void Keeps_the_minimum_distance()
        {
            var t = WarAB();
            Tick(t, 0, 90f);
            Tick(t, 1, 30f);
            Tick(t, 2, 70f);
            Assert.Equal(30f, t.Flush(3)[0].MinDistance);
        }

        [Fact]
        public void Battle_flag_needs_an_open_episode_of_that_pair()
        {
            var t = WarAB();
            t.MarkBattle("A@1", "B@2"); // before the start: ignored
            Tick(t, 0, 50f);
            t.MarkBattle("A@1", "X@3");
            Assert.False(t.Flush(1)[0].Battle);

            t = WarAB();
            Tick(t, 0, 50f);
            t.MarkBattle("B@2", "A@1"); // order irrelevant
            Assert.True(t.Flush(1)[0].Battle);
        }

        [Fact]
        public void Ends_when_an_army_is_gone_or_the_war_ends()
        {
            var t = WarAB();
            Tick(t, 0, 50f);
            List<ArmyEncounter> gone = t.Update(1, new[] { S("A@1", "a", 0f) }, R);
            Assert.Equal("gone", gone[0].End);

            bool war = true;
            t = new ArmyEncounterTracker((a, b) => war);
            t.Update(0, new[] { S("A@1", "a", 0f), S("B@2", "b", 10f) }, R);
            war = false;
            List<ArmyEncounter> peace = t.Update(1, new[] { S("A@1", "a", 0f), S("B@2", "b", 10f) }, R);
            Assert.Equal("peace", peace[0].End);
        }

        [Fact]
        public void Open_episodes_end_at_the_run_end_marked_open()
        {
            var t = WarAB();
            Tick(t, 0, 50f);
            Tick(t, 3, 50f);
            List<ArmyEncounter> open = t.Flush(10);
            Assert.Single(open);
            Assert.True(open[0].Open);
            Assert.Equal(10, open[0].DurationHours);
            Assert.Empty(t.Flush(11));
        }
    }
}
