using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class LogFiguresTests
    {
        [Fact]
        public void Tenth_RoundsToOneDecimal_AndSeparatesNinetyFromThirty()
        {
            Assert.Equal("0.9", LogFigures.Tenth(0.93f));
            Assert.Equal("0.3", LogFigures.Tenth(0.3f));
            Assert.Equal("0.9", LogFigures.Tenth(0.9f));
            Assert.NotEqual(LogFigures.Tenth(0.9f), LogFigures.Tenth(0.3f));
        }

        [Fact]
        public void Tenth_DriftWithinATenth_StaysTheSame()
        {
            Assert.Equal(LogFigures.Tenth(0.62f), LogFigures.Tenth(0.58f));
            Assert.NotEqual(LogFigures.Tenth(0.62f), LogFigures.Tenth(0.74f));
        }

        [Fact]
        public void Baseline_NamesTheRealmAndTheRatio()
        {
            Assert.Equal("baseline Vlandia: typically fights at 1.73:1, overkill is measured from there",
                LogFigures.Baseline("Vlandia", 1.7312f));
        }

        [Fact]
        public void FactorMeans_AveragesPerFactorInFirstSeenOrder()
        {
            var means = new FactorMeans();
            means.Add("overkill", 1f);
            means.Add("overkill", 0.5f);
            means.Add("front", 1.2f);

            Assert.Equal("factor means today (x1.00 = no effect): overkill x0.75 over 2, front x1.20 over 1", means.Line());
        }

        [Fact]
        public void FactorMeans_SaysSoWhenNothingWasScored_AndForgetsOnClear()
        {
            var means = new FactorMeans();
            Assert.Equal("factor means today: nothing scored", means.Line());
            means.Add("overkill", 0.5f);
            means.Clear();
            Assert.Equal("factor means today: nothing scored", means.Line());
        }
    }
}
