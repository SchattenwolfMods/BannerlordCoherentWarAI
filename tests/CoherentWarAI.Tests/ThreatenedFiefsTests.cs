using System.Collections.Generic;
using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class ThreatenedFiefsTests
    {
        [Fact]
        public void Siege_AlwaysCounts_EvenInPeaceTimeMeasure()
        {
            Assert.True(ThreatenedFiefs.TryClassify(true, false, 0f, out FiefThreatReason reason, out float threat));
            Assert.Equal(FiefThreatReason.Siege, reason);
            Assert.Equal(1f, threat);
        }

        [Fact]
        public void EnemyAtGate_CountsFromThreshold_WhileAtWar()
        {
            Assert.True(ThreatenedFiefs.TryClassify(false, true, ThreatenedFiefs.EnemyAtGateThreshold, out FiefThreatReason reason, out _));
            Assert.Equal(FiefThreatReason.EnemyAtGate, reason);
            Assert.False(ThreatenedFiefs.TryClassify(false, true, 0.49f, out _, out _));
        }

        [Fact]
        public void NoWar_NoGateThreat()
        {
            Assert.False(ThreatenedFiefs.TryClassify(false, false, 3f, out _, out _));
        }

        [Fact]
        public void Sort_PutsSiegesFirst_ThenByThreat_StableForTies()
        {
            var list = new List<ThreatenedFief<string>>
            {
                new ThreatenedFief<string>("gateLow", FiefThreatReason.EnemyAtGate, 0.6f),
                new ThreatenedFief<string>("siegeA", FiefThreatReason.Siege, 1f),
                new ThreatenedFief<string>("gateHigh", FiefThreatReason.EnemyAtGate, 0.9f),
                new ThreatenedFief<string>("siegeB", FiefThreatReason.Siege, 1f),
            };
            ThreatenedFiefs.SortByUrgency(list);
            Assert.Equal(new[] { "siegeA", "siegeB", "gateHigh", "gateLow" }, list.ConvertAll(f => f.Fief));
        }

        [Fact]
        public void Cache_ServesSameDayOnly()
        {
            var cache = new ThreatenedFiefCache<string, string>();
            var fiefs = new List<ThreatenedFief<string>> { new ThreatenedFief<string>("f", FiefThreatReason.Siege, 1f) };
            cache.Store("realm", 5, fiefs);
            Assert.True(cache.TryGet("realm", 5, out List<ThreatenedFief<string>> got));
            Assert.Same(fiefs, got);
            Assert.False(cache.TryGet("realm", 6, out _));
            Assert.False(cache.TryGet("other", 5, out _));
            cache.Clear();
            Assert.False(cache.TryGet("realm", 5, out _));
        }
    }
}
