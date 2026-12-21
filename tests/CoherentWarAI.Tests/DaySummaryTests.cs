using System.Collections.Generic;
using System.Linq;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class DaySummaryTests
    {
        private static readonly DayFeature Counted = new DayFeature("hunt", "bandit hunting", "EnableBanditHunting", false,
            new DayResult("hunts", "hunts started"));

        private static readonly DayFeature Logged = new DayFeature("drill", "border drill", "EnableBorderDrill", true,
            new DayResult("fiefs", "fiefs drilled"), new DayResult("xp", "XP in total"));

        private static List<string> Render(DaySummary summary, IList<DecisionTally> tallies = null, params DayFeature[] features)
        {
            return summary.Lines(features, f => true, tallies);
        }

        [Fact]
        public void AFeatureThatDidNothing_SaysSo()
        {
            var summary = new DaySummary();
            List<string> lines = Render(summary, null, Counted, Logged);
            Assert.Equal(new[] { "bandit hunting: 0 today", "border drill: 0 today" }, lines.ToArray());
        }

        [Fact]
        public void CountedFeature_ShowsDecisionsAndResults_WithoutNewOrChanged()
        {
            var summary = new DaySummary();
            summary.Add("hunt", DaySummary.Decisions, 3);
            summary.Add("hunt", "hunts");
            summary.Add("hunt", "hunts");

            Assert.Equal("bandit hunting: 3 decisions; hunts started 2", Render(summary, null, Counted)[0]);
        }

        [Fact]
        public void LoggedFeature_ShowsNewOrChanged_FromTheTrackerTally()
        {
            var summary = new DaySummary();
            summary.Add("drill", "fiefs", 12);
            summary.Add("drill", "xp", 40);
            var tallies = new List<DecisionTally> { new DecisionTally { Feature = "drill", Decisions = 12, Changed = 2 } };

            Assert.Equal("border drill: 12 decisions, 2 new or changed; fiefs drilled 12, XP in total 40", Render(summary, tallies, Logged)[0]);
        }

        [Fact]
        public void DecidedHelper_CountsDecisionsAndChanges()
        {
            var summary = new DaySummary();
            summary.Decided("drill", true);
            summary.Decided("drill", false);
            Assert.Equal(2, summary.Get("drill", DaySummary.Decisions));
            Assert.Equal(1, summary.Get("drill", DaySummary.Changed));
        }

        [Fact]
        public void CountersAndTallies_AddUp()
        {
            var summary = new DaySummary();
            summary.Decided("drill", true);
            var tallies = new List<DecisionTally> { new DecisionTally { Feature = "drill", Decisions = 4, Changed = 1 } };
            Assert.StartsWith("border drill: 5 decisions, 2 new or changed", Render(summary, tallies, Logged)[0]);
        }

        [Fact]
        public void Set_ReplacesALevel()
        {
            var summary = new DaySummary();
            summary.Set("hunt", "hunts", 5);
            summary.Set("hunt", "hunts", 2);
            Assert.Equal(2, summary.Get("hunt", "hunts"));
        }

        [Fact]
        public void FeaturesSwitchedOff_AreLeftOut()
        {
            var summary = new DaySummary();
            List<string> lines = summary.Lines(new[] { Counted, Logged }, f => f.Key != "hunt", null);
            Assert.Equal(new[] { "border drill: 0 today" }, lines.ToArray());
        }

        [Fact]
        public void Clear_StartsTheNextDayAtZero()
        {
            var summary = new DaySummary();
            summary.Add("hunt", "hunts", 4);
            summary.Clear();
            Assert.Equal("bandit hunting: 0 today", Render(summary, null, Counted)[0]);
        }

        [Fact]
        public void Lines_FollowTheOrderOfTheCatalog()
        {
            var summary = new DaySummary();
            List<string> lines = Render(summary, null, Logged, Counted);
            Assert.StartsWith("border drill", lines[0]);
            Assert.StartsWith("bandit hunting", lines[1]);
        }

        [Fact]
        public void EveryCatalogFeature_IsKeyedUniquely_AndGuardedByARealSetting()
        {
            Assert.Equal(DayFeatures.All.Length, DayFeatures.All.Select(f => f.Key).Distinct().Count());

            var settings = new CoherentWarAISettings();
            foreach (DayFeature feature in DayFeatures.All)
            {
                Assert.NotNull(feature.EnabledBy);
                Assert.True(typeof(CoherentWarAISettings).GetField(feature.EnabledBy) != null,
                    feature.Key + " is guarded by " + feature.EnabledBy + ", which the settings object does not have");
            }
            Assert.Contains(DayFeatures.All, f => DayFeatures.IsOn(settings, f));
        }

        // Every switch is either reported in the daily summary or named here with the reason.
        private static readonly Dictionary<string, string> NotInTheDaySummary = new Dictionary<string, string>
        {
            // EnableLogging guards the army encounter line (log only), so no switch is excluded at the moment.
        };

        [Fact]
        public void EveryEnableSwitch_HasADayLine_OrIsExcludedWithAReason()
        {
            var reported = new HashSet<string>(DayFeatures.All.Select(f => f.EnabledBy));
            var missing = typeof(CoherentWarAISettings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Where(f => f.FieldType == typeof(bool) && f.Name.StartsWith("Enable", System.StringComparison.Ordinal))
                .Select(f => f.Name)
                .Where(name => !reported.Contains(name) && !NotInTheDaySummary.ContainsKey(name))
                .ToList();

            Assert.True(missing.Count == 0,
                "no [Day] line (add a DayFeature to DayFeatures.All, or exclude with a reason): " + string.Join(", ", missing));
            Assert.All(NotInTheDaySummary.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
            Assert.DoesNotContain(NotInTheDaySummary.Keys, name => reported.Contains(name));
        }

        [Fact]
        public void IsOn_FollowsTheSetting()
        {
            var settings = new CoherentWarAISettings { EnableBorderDrill = false };
            DayFeature drill = DayFeatures.All.Single(f => f.Key == DayFeatures.Drill);
            DayFeature patrol = DayFeatures.All.Single(f => f.Key == DayFeatures.Patrol);

            Assert.False(DayFeatures.IsOn(settings, drill));
            Assert.True(DayFeatures.IsOn(settings, patrol));
        }

        [Fact]
        public void IsOn_UnknownSettingOrNoSettings_CountsAsOn()
        {
            var feature = new DayFeature("x", "x", "NoSuchSetting", false);
            Assert.True(DayFeatures.IsOn(new CoherentWarAISettings(), feature));
            Assert.True(DayFeatures.IsOn(null, DayFeatures.All[0]));
        }

        [Fact]
        public void HoldabilityIsOffByDefault_SoItGetsNoLine()
        {
            var settings = new CoherentWarAISettings();
            List<string> lines = new DaySummary().Lines(DayFeatures.All, f => DayFeatures.IsOn(settings, f), null);
            Assert.DoesNotContain(lines, l => l.StartsWith("holdability"));
            Assert.Contains(lines, l => l.StartsWith("border drill"));
        }
    }
}
