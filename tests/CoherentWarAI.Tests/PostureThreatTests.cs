using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    /// <summary>
    /// The realm threat ratio behind the war posture (T-0143). It used to read
    /// vanilla's NearbyLandThreatIntensity, which counts bandits and the realm's
    /// own alarmed caravans and villagers and saturates, so a bandit problem kept
    /// realms permanently defensive. It now uses the garrison's own measure.
    /// </summary>
    public class PostureThreatTests
    {
        private const float Radius = 30f;
        private const float Defenders = 300f;
        private const float AllyWeight = 0.25f;
        private const float Cap = GarrisonPlanner.DefaultThreatCap;

        private static NearbyForce Lord(float strength, float distance, ForceStance stance) =>
            new NearbyForce(strength, distance, Radius, true, false, stance);

        private static NearbyForce NonLord(float strength, float distance, ForceStance stance) =>
            new NearbyForce(strength, distance, Radius, false, false, stance);

        private static float FiefThreat(bool atWar, params NearbyForce[] forces) =>
            PosturePlanner.FiefThreat(false, atWar,
                GarrisonPlanner.ActiveThreat(forces, Defenders, AllyWeight, Cap));

        [Fact]
        public void BanditsAtTheGateDoNotThreatenAFiefAtWar()
        {
            // Two large bandit groups right at the gate: vanilla's intensity would
            // read this as an attack; the posture must not.
            Assert.Equal(0f, FiefThreat(true,
                NonLord(400f, 0f, ForceStance.Hostile),
                NonLord(400f, 5f, ForceStance.Hostile)));
        }

        [Fact]
        public void OwnCaravansAndVillagersDoNotThreatenAFief()
        {
            // Alarmed own caravans and villagers added a flat amount to vanilla's
            // intensity; they are neither hostile nor lord forces here.
            Assert.Equal(0f, FiefThreat(true,
                NonLord(80f, 2f, ForceStance.Friendly),
                NonLord(40f, 4f, ForceStance.Friendly)));
        }

        [Fact]
        public void EnemyHostMatchingTheDefenceCountsFully()
        {
            // An army of 600 at half the radius weighs 300 - parity with the defence.
            Assert.Equal(1f, FiefThreat(true, Lord(600f, Radius / 2f, ForceStance.Hostile)), 3);
        }

        [Fact]
        public void OvermatchIsCappedAtOneFief()
        {
            Assert.Equal(1f, FiefThreat(true, Lord(5000f, 0f, ForceStance.Hostile)));
        }

        [Fact]
        public void LoneEnemyLordCountsPartially()
        {
            // 150 at the gate against 300 defenders: half a fief.
            Assert.Equal(0.5f, FiefThreat(true, Lord(150f, 0f, ForceStance.Hostile)), 3);
        }

        [Fact]
        public void BanditsDoNotAddToARealEnemy()
        {
            float lordOnly = FiefThreat(true, Lord(150f, 0f, ForceStance.Hostile));
            float withBandits = FiefThreat(true,
                Lord(150f, 0f, ForceStance.Hostile),
                NonLord(500f, 0f, ForceStance.Hostile));
            Assert.Equal(lordOnly, withBandits);
        }

        [Fact]
        public void NoThreatInPeaceExceptASiege()
        {
            Assert.Equal(0f, FiefThreat(false, Lord(5000f, 0f, ForceStance.Hostile)));
            Assert.Equal(1f, PosturePlanner.FiefThreat(true, false, 0f));
        }

        [Fact]
        public void SiegeAlwaysCountsFully()
        {
            Assert.Equal(1f, PosturePlanner.FiefThreat(true, true, 0f));
        }

        [Fact]
        public void NegativeThreatIsClampedToZero()
        {
            Assert.Equal(0f, PosturePlanner.FiefThreat(false, true, -2f));
        }

        [Theory]
        [InlineData(0f, 0, 0f)]       // no fortifications -> nothing to threaten
        [InlineData(0f, 10, 0f)]
        [InlineData(2.5f, 10, 0.25f)]
        [InlineData(10f, 10, 1f)]
        [InlineData(12f, 10, 1f)]     // defensive clamp
        public void ThreatRatioIsTheMeanFiefThreat(float summed, int count, float expected)
        {
            Assert.Equal(expected, PosturePlanner.ThreatRatio(summed, count), 3);
        }

        // Consumers of the ratio keep their thresholds (0.25); these pin down what
        // they now mean under the graded measure (calibration, review W2).
        [Fact]
        public void SingleWarNeedsMoreThanAQuarterOfTheRealmAtParityForADefenseMarshal()
        {
            // Twelve fiefs, one war: enemies at parity before three of them is exactly
            // a quarter - not enough (strict); a fourth fief at half threat tips it.
            Domain atThree = DelegationPlanner.DesiredDomains(0, 1, PosturePlanner.ThreatRatio(3f, 12), 0, 0);
            Domain atThreeAndAHalf = DelegationPlanner.DesiredDomains(0, 1, PosturePlanner.ThreatRatio(3.5f, 12), 0, 0);
            Assert.Equal(Domain.None, atThree & Domain.Defense);
            Assert.Equal(Domain.Defense, atThreeAndAHalf & Domain.Defense);
        }

        [Fact]
        public void BanditsNoLongerKeepAStrongerRealmFromHuntingThem()
        {
            float summed = 0f;
            for (int i = 0; i < 12; i++)
            {
                summed += FiefThreat(true, NonLord(300f, 0f, ForceStance.Hostile));
            }
            float ratio = PosturePlanner.ThreatRatio(summed, 12);

            Assert.True(BanditHuntPlanner.RealmMaySpareLords(ratio, 1500f, 1000f,
                BanditHuntPlanner.DefaultMaxThreatRatio, BanditHuntPlanner.DefaultRequiredSuperiority));
            // Superiority still decides: an even war spares nobody.
            Assert.False(BanditHuntPlanner.RealmMaySpareLords(ratio, 1000f, 1000f,
                BanditHuntPlanner.DefaultMaxThreatRatio, BanditHuntPlanner.DefaultRequiredSuperiority));
        }

        [Fact]
        public void BanditRiddenRealmAtWarKeepsItsOffensiveSlots()
        {
            // Every one of ten fiefs has bandits at the gate. Under the old measure
            // that read as a fully threatened realm (0 attackers); now the realm keeps
            // its unthreatened share.
            float summed = 0f;
            for (int i = 0; i < 10; i++)
            {
                summed += FiefThreat(true, NonLord(300f, 0f, ForceStance.Hostile));
            }
            float ratio = PosturePlanner.ThreatRatio(summed, 10);

            Assert.Equal(0f, ratio);
            Assert.Equal(3, PosturePlanner.AggressiveSlotCount(10, ratio,
                PosturePlanner.DefaultAggressiveShare, PosturePlanner.DefaultMinimumDefenders));
        }
    }
}
