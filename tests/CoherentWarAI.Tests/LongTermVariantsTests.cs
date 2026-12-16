using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CoherentWarAI.Scenarios;
using CoherentWarAI.Settings;
using Xunit;

namespace CoherentWarAI.Tests
{
    /// <summary>The long-term variants (T-0632) decide what a rig run proves, so a wrong switch would falsify a comparison.</summary>
    public class LongTermVariantsTests
    {
        private static readonly LongTermVariant[] All =
            Enum.GetValues(typeof(LongTermVariant)).Cast<LongTermVariant>().Where(v => v != LongTermVariant.None).ToArray();

        // Switches that only show or report something, or (Holdability) belong to no tested group.
        private static readonly string[] NoEffectOnLords =
        {
            "EnableDefensePanel", "EnableWarMessages", "EnableWarSituationWindow", "ShowUnknownSettlementMarkers", "EnableHoldability"
        };

        private static Dictionary<string, bool> Defaults()
        {
            var settings = new CoherentWarAISettings();
            return typeof(CoherentWarAISettings).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.FieldType == typeof(bool) && LongTermVariants.IsSwitch(f.Name))
                .ToDictionary(f => f.Name, f => (bool)f.GetValue(settings));
        }

        private static HashSet<string> OnIn(LongTermVariant variant)
        {
            return new HashSet<string>(Defaults().Where(p => LongTermVariants.ExpectedSwitch(variant, p.Key, p.Value)).Select(p => p.Key));
        }

        [Fact]
        public void EveryVariantHasItsOwnIdAndIsFoundInTheRunConfig()
        {
            Assert.Equal(All.Length, All.Select(LongTermVariants.Id).Distinct().Count());
            foreach (LongTermVariant variant in All)
            {
                Assert.NotEqual("none", LongTermVariants.Name(variant));
                Assert.Equal(variant, LongTermVariants.FromRunConfig("seed=1\r\nhealth=coherentwarai.health," + LongTermVariants.Id(variant) + "\r\n"));
            }

            Assert.Equal(LongTermVariant.None, LongTermVariants.FromRunConfig("health=coherentwarai.health"));
        }

        [Fact]
        public void OnIsTheCodeDefaultAndOffIsNothing()
        {
            Assert.Equal(Defaults().Where(p => p.Value).Select(p => p.Key).OrderBy(n => n), OnIn(LongTermVariant.On).OrderBy(n => n));
            Assert.Empty(OnIn(LongTermVariant.Off));
        }

        [Theory]
        [InlineData(LongTermVariant.OnlyDoctrine, LongTermVariant.NoDoctrine)]
        [InlineData(LongTermVariant.OnlyOrders, LongTermVariant.NoOrders)]
        [InlineData(LongTermVariant.OnlyScoring, LongTermVariant.NoScoring)]
        [InlineData(LongTermVariant.OnlyFiefs, LongTermVariant.NoFiefs)]
        [InlineData(LongTermVariant.OnlyBandits, LongTermVariant.NoBandits)]
        public void OnlyAndWithoutAreTheTwoHalvesOfOn(LongTermVariant only, LongTermVariant without)
        {
            HashSet<string> kept = OnIn(only);
            HashSet<string> rest = OnIn(without);
            Assert.NotEmpty(kept);
            Assert.Empty(kept.Intersect(rest));
            Assert.Equal(OnIn(LongTermVariant.On).OrderBy(n => n), kept.Union(rest).OrderBy(n => n));
        }

        [Fact]
        public void ThePostureIsOffByDefaultButItsOwnVariantStillSwitchesItOn()
        {
            Assert.DoesNotContain("EnableDefensivePosture", OnIn(LongTermVariant.On));
            Assert.Equal(OnIn(LongTermVariant.On).OrderBy(n => n), OnIn(LongTermVariant.NoPosture).OrderBy(n => n));
            Assert.Equal(new[] { "EnableDefensivePosture" }, OnIn(LongTermVariant.OnlyPosture));
        }

        [Fact]
        public void EverySwitchThatMovesLordsOrTroopsIsInExactlyOneGroup()
        {
            List<string> grouped = All.Where(v => v.ToString().StartsWith("Only", StringComparison.Ordinal)).SelectMany(OnIn).ToList();
            Assert.Equal(grouped.Count, grouped.Distinct().Count());
            Assert.Equal(Defaults().Keys.Except(NoEffectOnLords).OrderBy(n => n), grouped.OrderBy(n => n));
        }

        [Fact]
        public void MismatchesNamesTheSwitchThatIsNotInForce()
        {
            Dictionary<string, bool> defaults = Defaults();
            var actual = defaults.ToDictionary(p => p.Key, p => LongTermVariants.ExpectedSwitch(LongTermVariant.NoScoring, p.Key, p.Value));
            Assert.Empty(LongTermVariants.Mismatches(LongTermVariant.NoScoring, actual, defaults));
            actual["CountNearbyDefenders"] = true;
            Assert.Equal(new[] { "CountNearbyDefenders" }, LongTermVariants.Mismatches(LongTermVariant.NoScoring, actual, defaults));
        }
    }
}
