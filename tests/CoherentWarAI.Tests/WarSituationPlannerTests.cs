using System.Collections.Generic;
using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class WarSituationPlannerTests
    {
        [Fact]
        public void NullSnapshot_GivesEmptyView()
        {
            WarSituationView view = WarSituationPlanner.Plan(null);
            Assert.True(view.Offense.IsEmpty && view.Defense.IsEmpty && view.Naval.IsEmpty);
            Assert.Null(view.PrimaryEnemy);
            Assert.Empty(view.Fiefs);
            Assert.Empty(view.Sightings);
            Assert.Empty(view.Patrols);
        }

        [Theory]
        [InlineData(0f, 0)]
        [InlineData(0.345f, 35)]
        [InlineData(1f, 100)]
        [InlineData(7f, 100)]
        [InlineData(-1f, 0)]
        [InlineData(float.NaN, 0)]
        public void Percent_IsClampedAndFinite(float share, int expected)
        {
            Assert.Equal(expected, WarSituationPlanner.Percent(share));
        }

        [Fact]
        public void Attackers_NeverExceedLords()
        {
            WarSituationView view = WarSituationPlanner.Plan(new WarSituationSnapshot { LordCount = 5, AttackersAllowed = 9 });
            Assert.Equal(5, view.AttackersAllowed);
        }

        [Fact]
        public void EmptyPrimaryEnemy_ReadsAsNone()
        {
            Assert.Null(WarSituationPlanner.Plan(new WarSituationSnapshot { PrimaryEnemy = "" }).PrimaryEnemy);
            Assert.Equal("Sturgia", WarSituationPlanner.Plan(new WarSituationSnapshot { PrimaryEnemy = "Sturgia" }).PrimaryEnemy);
        }

        [Fact]
        public void Holders_DedupedAndCapped()
        {
            WarSituationSnapshot snap = new WarSituationSnapshot
            {
                OffenseHolders = new List<string> { "A", "A", "", "B", "C", "D", "E" }
            };
            HolderRow row = WarSituationPlanner.Plan(snap).Offense;
            Assert.Equal(new[] { "A", "B", "C" }, row.Names);
            Assert.Equal(2, row.More);
        }

        [Fact]
        public void Fiefs_SiegeFirstThenByThreat_AndCapped()
        {
            WarSituationSnapshot snap = new WarSituationSnapshot();
            snap.ThreatenedFiefs.Add(new ThreatenedFief<string>("Gate-low", FiefThreatReason.EnemyAtGate, 0.6f));
            snap.ThreatenedFiefs.Add(new ThreatenedFief<string>("Gate-high", FiefThreatReason.EnemyAtGate, 0.9f));
            snap.ThreatenedFiefs.Add(new ThreatenedFief<string>("Siege", FiefThreatReason.Siege, 1f));
            for (int i = 0; i < 6; i++)
            {
                snap.ThreatenedFiefs.Add(new ThreatenedFief<string>("Extra" + i, FiefThreatReason.EnemyAtGate, 0.5f));
            }
            WarSituationView view = WarSituationPlanner.Plan(snap);
            Assert.Equal(WarSituationPlanner.MaxFiefRows, view.Fiefs.Count);
            Assert.Equal("Siege", view.Fiefs[0].Name);
            Assert.Equal("Gate-high", view.Fiefs[1].Name);
            Assert.Equal(90, view.Fiefs[1].ThreatPercent);
            Assert.Equal(3, view.MoreFiefs);
        }

        [Fact]
        public void Sightings_NewestFirst_RoundedAndCapped()
        {
            WarSituationSnapshot snap = new WarSituationSnapshot();
            snap.Sightings.Add(new KnownSighting("a", "Old", true, 900f, 0f, 0f, 20.4f));
            snap.Sightings.Add(new KnownSighting("b", "New", false, 120.6f, 0f, 0f, 1.6f));
            snap.Sightings.Add(new KnownSighting("c", "NewBig", true, 800f, 0f, 0f, 1.6f));
            for (int i = 0; i < 5; i++)
            {
                snap.Sightings.Add(new KnownSighting("x" + i, "X" + i, false, 10f, 0f, 0f, 30f + i));
            }
            WarSituationView view = WarSituationPlanner.Plan(snap);
            Assert.Equal(WarSituationPlanner.MaxSightingRows, view.Sightings.Count);
            Assert.Equal("NewBig", view.Sightings[0].Name);
            Assert.Equal("New", view.Sightings[1].Name);
            Assert.Equal(121, view.Sightings[1].Strength);
            Assert.Equal(2, view.Sightings[1].AgeHours);
            Assert.Equal("Old", view.Sightings[2].Name);
            Assert.Equal(2, view.MoreSightings);
        }

        [Fact]
        public void Sightings_NonFiniteValuesDoNotThrow()
        {
            WarSituationSnapshot snap = new WarSituationSnapshot();
            snap.Sightings.Add(new KnownSighting("a", "A", false, float.NaN, 0f, 0f, float.PositiveInfinity));
            WarSituationView view = WarSituationPlanner.Plan(snap);
            Assert.Equal(0, view.Sightings[0].Strength);
            Assert.Equal(0, view.Sightings[0].AgeHours);
        }

        [Fact]
        public void Patrols_Capped()
        {
            WarSituationSnapshot snap = new WarSituationSnapshot();
            for (int i = 0; i < 6; i++)
            {
                snap.Patrols.Add(new PatrolEntry("Lord" + i, null));
            }
            WarSituationView view = WarSituationPlanner.Plan(snap);
            Assert.Equal(WarSituationPlanner.MaxPatrolRows, view.Patrols.Count);
            Assert.Equal(2, view.MorePatrols);
            Assert.Equal("", view.Patrols[0].PortName);
        }

        [Fact]
        public void Keys_DefaultIsOfferedAndTheMcmDefaultIndexPointsAtIt()
        {
            Assert.Contains(WarSituationKeys.Default, WarSituationKeys.Choices);
            Assert.Equal(WarSituationKeys.Default, WarSituationKeys.Choices[1]);
            Assert.Equal(WarSituationKeys.None, WarSituationKeys.Choices[0]);
            Assert.Equal(WarSituationKeys.Choices.Length, new HashSet<string>(WarSituationKeys.Choices).Count);
        }
    }
}
