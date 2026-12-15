using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class DefensePanelPlannerTests
    {
        [Theory]
        [InlineData(0f, DefenseThreatLevel.Calm)]
        [InlineData(0.0999f, DefenseThreatLevel.Calm)]
        [InlineData(0.1f, DefenseThreatLevel.Watchful)]
        [InlineData(0.4999f, DefenseThreatLevel.Watchful)]
        [InlineData(0.5f, DefenseThreatLevel.Threatened)]
        [InlineData(0.9999f, DefenseThreatLevel.Threatened)]
        [InlineData(1.0f, DefenseThreatLevel.Severe)]
        [InlineData(4.0f, DefenseThreatLevel.Severe)]
        public void ThreatLevel_BandEdges(float threat, DefenseThreatLevel expected)
        {
            Assert.Equal(expected, DefensePanelPlanner.ThreatLevel(threat, false));
        }

        [Fact]
        public void ThreatLevel_SiegeOverridesValue()
        {
            Assert.Equal(DefenseThreatLevel.Besieged, DefensePanelPlanner.ThreatLevel(0f, true));
        }

        [Fact]
        public void ThreatLevel_NaNIsCalm()
        {
            Assert.Equal(DefenseThreatLevel.Calm, DefensePanelPlanner.ThreatLevel(float.NaN, false));
        }

        [Fact]
        public void Bars_StrongerSideFillsItsBar()
        {
            DefensePanelPlanner.Bars(100f, 400f, out float own, out float enemy);
            Assert.Equal(0.25f, own, 3);
            Assert.Equal(1f, enemy, 3);
        }

        [Fact]
        public void Bars_NoEnemyFillsOwnBarOnly()
        {
            DefensePanelPlanner.Bars(120f, 0f, out float own, out float enemy);
            Assert.Equal(1f, own, 3);
            Assert.Equal(0f, enemy, 3);
        }

        [Fact]
        public void Bars_BothZeroOrNegative_AreEmpty()
        {
            DefensePanelPlanner.Bars(0f, 0f, out float own, out float enemy);
            Assert.Equal(0f, own);
            Assert.Equal(0f, enemy);
            DefensePanelPlanner.Bars(-5f, float.NaN, out own, out enemy);
            Assert.Equal(0f, own);
            Assert.Equal(0f, enemy);
        }

        [Fact]
        public void WageLimitStrength_UsesVanillaConversion()
        {
            Assert.Equal(40f, DefensePanelPlanner.WageLimitStrength(600, 10f), 3);
            Assert.Equal(0f, DefensePanelPlanner.WageLimitStrength(0, 10f));
            Assert.Equal(0f, DefensePanelPlanner.WageLimitStrength(600, 0f));
        }

        [Fact]
        public void DrillGoldPerDay_IsTheSurchargeShare()
        {
            // 130 with the surcharge, 100 without -> exactly 30 gold of it is drill.
            Assert.Equal(30, DefensePanelPlanner.DrillGoldPerDay(130, 100));
            Assert.Equal(0, DefensePanelPlanner.DrillGoldPerDay(100, 100));
            Assert.Equal(0, DefensePanelPlanner.DrillGoldPerDay(90, 100));
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        public void Finite_TurnsNonFiniteIntoZero(float value)
        {
            Assert.Equal(0f, DefensePanelPlanner.Finite(value));
            Assert.Equal(2.5f, DefensePanelPlanner.Finite(2.5f));
        }

        [Fact]
        public void Plan_NonFiniteInputs_NeverReachTheView()
        {
            DefensePanelView view = DefensePanelPlanner.Plan(new DefensePanelSnapshot
            {
                ActiveThreat = float.PositiveInfinity,
                GarrisonStrength = float.NaN,
                MilitiaStrength = float.PositiveInfinity,
                TargetStrength = float.NaN,
                WageLimitStrength = float.NaN,
                DetachmentHours = float.PositiveInfinity,
                KnownEnemies = new[] { new KnownEnemyGroup("x", float.NaN, 1f) },
            });
            Assert.Equal(0f, view.ThreatValue);
            Assert.Equal(DefenseThreatLevel.Calm, view.ThreatLevel);
            Assert.Equal(0, view.TargetStrength);
            Assert.Equal(0, view.ActualStrength);
            Assert.False(float.IsNaN(view.OwnBar) || float.IsInfinity(view.OwnBar));
            Assert.False(float.IsNaN(view.TargetFill) || float.IsInfinity(view.TargetFill));
            Assert.Equal(0f, DefensePanelPlanner.TravelDays(float.PositiveInfinity, 1f));
        }

        [Fact]
        public void Recommend_Siege_BeatsEverything()
        {
            Assert.Equal(DefenseRecommendation.UnderSiege,
                DefensePanelPlanner.Recommend(DefenseThreatLevel.Besieged, 10f, 320f, true, 240f));
        }

        [Fact]
        public void Recommend_WageLimitBelowTarget_WhenShort()
        {
            Assert.Equal(DefenseRecommendation.RaiseWageLimit,
                DefensePanelPlanner.Recommend(DefenseThreatLevel.Calm, 200f, 320f, true, 240f));
        }

        [Fact]
        public void Recommend_WageLimitBelowTarget_IgnoredWhenGarrisonAlreadyAtTarget()
        {
            Assert.Equal(DefenseRecommendation.CalmTroopsMayLeave,
                DefensePanelPlanner.Recommend(DefenseThreatLevel.Calm, 320f, 320f, true, 240f));
        }

        [Fact]
        public void Recommend_WageLimitBeatsHold()
        {
            Assert.Equal(DefenseRecommendation.RaiseWageLimit,
                DefensePanelPlanner.Recommend(DefenseThreatLevel.Severe, 200f, 320f, true, 240f));
        }

        [Fact]
        public void Recommend_Threatened_HoldsTroops()
        {
            Assert.Equal(DefenseRecommendation.HoldTroops,
                DefensePanelPlanner.Recommend(DefenseThreatLevel.Threatened, 320f, 320f, false, 0f));
            Assert.Equal(DefenseRecommendation.HoldTroops,
                DefensePanelPlanner.Recommend(DefenseThreatLevel.Severe, 100f, 320f, false, 0f));
        }

        [Fact]
        public void Recommend_Watchful_DoesNotHold()
        {
            Assert.Equal(DefenseRecommendation.CalmTroopsMayLeave,
                DefensePanelPlanner.Recommend(DefenseThreatLevel.Watchful, 320f, 320f, false, 0f));
        }

        [Theory]
        [InlineData(287f, DefenseRecommendation.Recruit)]
        [InlineData(288f, DefenseRecommendation.CalmTroopsMayLeave)]
        public void Recommend_RecruitEdgeAtNinetyPercent(float actual, DefenseRecommendation expected)
        {
            Assert.Equal(expected, DefensePanelPlanner.Recommend(DefenseThreatLevel.Calm, actual, 320f, false, 0f));
        }

        [Fact]
        public void Recommend_NoTarget_IsCalm()
        {
            Assert.Equal(DefenseRecommendation.CalmTroopsMayLeave,
                DefensePanelPlanner.Recommend(DefenseThreatLevel.Calm, 0f, 0f, true, 0f));
        }

        [Fact]
        public void Plan_FillsViewFromSnapshot()
        {
            var snapshot = new DefensePanelSnapshot
            {
                ActiveThreat = 0.7f,
                GarrisonStrength = 200f,
                MilitiaStrength = 50f,
                TargetStrength = 320f,
                HasWageLimit = true,
                WageLimit = 900,
                WageLimitStrength = 240f,
                KnownEnemies = new[] { new KnownEnemyGroup("A", 300f, 5f), new KnownEnemyGroup("B", 200f, 9f) },
                DrillXp = 3,
                DrillGoldPerDay = 30,
                DrillWagePercent = 9,
                PatrolEnabled = true,
            };

            DefensePanelView view = DefensePanelPlanner.Plan(snapshot);

            Assert.Equal(DefenseThreatLevel.Threatened, view.ThreatLevel);
            Assert.Equal(250f, view.OwnStrength);
            Assert.Equal(500f, view.EnemyStrength);
            Assert.Equal(0.5f, view.OwnBar, 3);
            Assert.Equal(1f, view.EnemyBar, 3);
            Assert.Equal(200, view.ActualStrength);
            Assert.Equal(320, view.TargetStrength);
            Assert.Equal(0.625f, view.TargetFill, 3);
            Assert.Equal(240, view.WageLimitStrength);
            Assert.Equal(DefenseRecommendation.RaiseWageLimit, view.Recommendation);
            Assert.Equal(3, view.DrillXp);
            Assert.Equal(30, view.DrillGoldPerDay);
            Assert.Equal(9, view.DrillWagePercent);
            Assert.True(view.PatrolEnabled);
            Assert.False(view.DetachmentOut);
        }

        [Fact]
        public void Plan_TargetFillIsClampedAndFullWithoutTarget()
        {
            DefensePanelView over = DefensePanelPlanner.Plan(new DefensePanelSnapshot { GarrisonStrength = 500f, TargetStrength = 320f });
            Assert.Equal(1f, over.TargetFill);
            DefensePanelView none = DefensePanelPlanner.Plan(new DefensePanelSnapshot { GarrisonStrength = 0f, TargetStrength = 0f });
            Assert.Equal(1f, none.TargetFill);
        }

        [Fact]
        public void Plan_EmptyEnemyListAllowed()
        {
            DefensePanelView view = DefensePanelPlanner.Plan(new DefensePanelSnapshot { GarrisonStrength = 100f, TargetStrength = 100f });
            Assert.Equal(0f, view.EnemyStrength);
            Assert.Equal(1f, view.OwnBar);
            Assert.Equal(DefenseRecommendation.CalmTroopsMayLeave, view.Recommendation);
        }
    }
}
