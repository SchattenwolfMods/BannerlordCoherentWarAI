using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class PostureScoringTests
    {
        // The full posture x mission table, derived from the v1.4.8 decompiles
        // (AiMilitaryBehavior skip + 1.2/0.8, DefaultTargetScoreCalculatingModel 1.2).
        [Theory]
        [InlineData(Posture.Neutral, PostureMission.Besieger, false, 1f)]
        [InlineData(Posture.Neutral, PostureMission.Raider, false, 1f)]
        [InlineData(Posture.Neutral, PostureMission.Defender, false, 1f)]
        [InlineData(Posture.Neutral, PostureMission.Other, false, 1f)]
        [InlineData(Posture.Defensive, PostureMission.Besieger, true, 0.8f)]
        [InlineData(Posture.Defensive, PostureMission.Raider, true, 0.8f)]
        [InlineData(Posture.Defensive, PostureMission.Defender, false, 1.44f)]
        [InlineData(Posture.Defensive, PostureMission.Other, false, 0.8f)]
        [InlineData(Posture.Aggressive, PostureMission.Besieger, false, 1.44f)]
        [InlineData(Posture.Aggressive, PostureMission.Raider, false, 1.44f)]
        [InlineData(Posture.Aggressive, PostureMission.Defender, true, 0.8f)]
        [InlineData(Posture.Aggressive, PostureMission.Other, false, 0.8f)]
        public void TargetSearch_MatchesVersion148(Posture posture, PostureMission mission, bool excluded, float factor)
        {
            Assert.Equal(excluded, PostureScoring.ExcludesMission(posture, mission));
            Assert.Equal(factor, PostureScoring.TargetScoreFactor(posture, mission), 4);
        }

        // Only the model's own 1.2 reached the value of a pursued objective.
        [Theory]
        [InlineData(Posture.Neutral, PostureMission.Besieger, 1f)]
        [InlineData(Posture.Neutral, PostureMission.Defender, 1f)]
        [InlineData(Posture.Defensive, PostureMission.Defender, 1.2f)]
        [InlineData(Posture.Defensive, PostureMission.Besieger, 1f)]
        [InlineData(Posture.Defensive, PostureMission.Raider, 1f)]
        [InlineData(Posture.Defensive, PostureMission.Other, 1f)]
        [InlineData(Posture.Aggressive, PostureMission.Besieger, 1.2f)]
        [InlineData(Posture.Aggressive, PostureMission.Raider, 1.2f)]
        [InlineData(Posture.Aggressive, PostureMission.Defender, 1f)]
        [InlineData(Posture.Aggressive, PostureMission.Other, 1f)]
        public void ObjectiveValue_GetsOnlyTheModelFactor(Posture posture, PostureMission mission, float factor)
        {
            Assert.Equal(factor, PostureScoring.ObjectiveValueFactor(posture, mission), 4);
        }

        [Fact]
        public void APostureNeverBoostsAMissionItExcludes()
        {
            foreach (Posture posture in new[] { Posture.Neutral, Posture.Defensive, Posture.Aggressive })
            {
                foreach (PostureMission mission in new[] { PostureMission.Besieger, PostureMission.Raider, PostureMission.Defender, PostureMission.Other })
                {
                    if (PostureScoring.ExcludesMission(posture, mission))
                    {
                        Assert.True(PostureScoring.TargetScoreFactor(posture, mission) < 1f);
                        Assert.Equal(1f, PostureScoring.ObjectiveValueFactor(posture, mission));
                    }
                }
            }
        }

        // The v1.5.7 party AI keeps the best behavior scoring strictly above -1 after
        // AiMilitaryBehavior multiplied the model's score by its distance, cohesion,
        // party-size, food and disband (0.25) factors - each >= 0, any possibly 0.
        // float.MinValue failed this: times 0 it is -0, and -0 > -1.
        [Theory]
        [InlineData(0f)]
        [InlineData(1e-30f)]
        [InlineData(0.25f)]
        [InlineData(1.25f)]
        [InlineData(float.MaxValue)]
        public void ExcludedScore_TimesAnyFactor_NeverBeatsTheSearchStart(float factor)
        {
            float scaled = PostureScoring.ExcludedMissionScore * factor;
            Assert.False(scaled > -1f);

            // Nothing in vanilla adds to a military behavior's score, but a mod might.
            foreach (float addition in new[] { float.Epsilon, 1e-30f, 1f, 1e30f, float.MaxValue })
            {
                Assert.False(scaled + addition > -1f);
            }
        }

        [Fact]
        public void ExcludedScore_ThroughTheWholeFactorChain_NeverBeatsTheSearchStart()
        {
            float[] factors = { 0f, 1e-30f, 0.25f, 1.25f, float.MaxValue };
            foreach (float distance in factors)
            {
                foreach (float cohesion in factors)
                {
                    foreach (float partySize in factors)
                    {
                        float score = PostureScoring.ExcludedMissionScore * (distance * cohesion * partySize) * 0.25f;
                        Assert.False(score > -1f);
                    }
                }
            }
        }
    }
}
