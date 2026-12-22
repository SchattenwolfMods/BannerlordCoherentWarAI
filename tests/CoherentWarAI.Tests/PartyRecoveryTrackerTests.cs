using CoherentWarAI.Scenarios;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class PartyRecoveryTrackerTests
    {
        private static PartyRecoveryTracker Lost(float strength = 100f, float tier = 3f)
        {
            var tracker = new PartyRecoveryTracker();
            tracker.Loss("h1", "k1", 10, strength, tier);
            return tracker;
        }

        [Fact]
        public void Strength_milestone_alone_keeps_the_episode_open()
        {
            PartyRecoveryTracker tracker = Lost();

            Assert.Null(tracker.Update("h1", 12, 79f, 3f, false));
            Assert.Equal(-1, Assert.Single(tracker.Open()).StrengthDays);
            Assert.Null(tracker.Update("h1", 15, 80f, 2.9f, false));
            Assert.Equal(5, Assert.Single(tracker.Open()).StrengthDays);
        }

        [Fact]
        public void Strength_and_tier_close_it_as_recovered()
        {
            PartyRecoveryTracker tracker = Lost();
            tracker.Update("h1", 15, 90f, 2f, false);

            PartyRecoveryTracker.Closed closed = tracker.Update("h1", 30, 85f, 3f, false);

            Assert.True(closed.Recovered);
            Assert.Null(closed.Reason);
            Assert.Equal("k1", closed.Episode.Kingdom);
            Assert.Equal(5, closed.Episode.StrengthDays);
            Assert.Equal(20, closed.FullDays);
            Assert.Equal(20, closed.Days);
            Assert.Empty(tracker.Open());
        }

        [Fact]
        public void Tier_without_strength_does_not_count()
        {
            PartyRecoveryTracker tracker = Lost();

            Assert.Null(tracker.Update("h1", 20, 50f, 5f, false));
            Assert.Equal(-1, Assert.Single(tracker.Open()).StrengthDays);
        }

        [Fact]
        public void A_further_defeat_keeps_the_original_baseline_and_counts()
        {
            PartyRecoveryTracker tracker = Lost();
            tracker.Loss("h1", "k1", 14, 40f, 1f);

            PartyRecoveryTracker.Episode episode = Assert.Single(tracker.Open());
            Assert.Equal(2, episode.Losses);
            Assert.Equal(100f, episode.Strength);
            Assert.Equal(3f, episode.MeanTier);
            Assert.Equal(10, episode.LossDay);
            Assert.Null(tracker.Update("h1", 16, 40f, 1f, false));
        }

        [Fact]
        public void A_loss_after_recovery_opens_a_new_episode()
        {
            PartyRecoveryTracker tracker = Lost();
            tracker.Update("h1", 20, 100f, 3f, false);

            tracker.Loss("h1", "k1", 25, 60f, 2f);

            PartyRecoveryTracker.Episode episode = Assert.Single(tracker.Open());
            Assert.Equal(1, episode.Losses);
            Assert.Equal(60f, episode.Strength);
        }

        [Fact]
        public void No_party_is_no_recovery()
        {
            PartyRecoveryTracker tracker = Lost(100f, 0f);

            Assert.Null(tracker.Update("h1", 20, 0f, 0f, false));
            Assert.Single(tracker.Open());
        }

        [Fact]
        public void A_zero_strength_baseline_opens_no_episode()
        {
            PartyRecoveryTracker tracker = Lost(0f, 0f);

            Assert.Empty(tracker.Open());
            Assert.Null(tracker.Update("h1", 11, 0f, 0f, false));
            tracker.Loss("h1", "k1", 20, 50f, 2f);
            Assert.Equal(50f, Assert.Single(tracker.Open()).Strength);
        }

        [Fact]
        public void Death_censors_and_keeps_the_strength_milestone()
        {
            PartyRecoveryTracker tracker = Lost();
            tracker.Update("h1", 13, 90f, 1f, false);

            PartyRecoveryTracker.Closed closed = tracker.Update("h1", 18, 100f, 4f, true);

            Assert.False(closed.Recovered);
            Assert.Equal("dead", closed.Reason);
            Assert.Equal(3, closed.Episode.StrengthDays);
            Assert.Equal(-1, closed.FullDays);
            Assert.Equal(8, closed.Days);
            Assert.Empty(tracker.Open());
        }

        [Fact]
        public void Run_end_censors_all_open_episodes()
        {
            PartyRecoveryTracker tracker = Lost();
            tracker.Loss("h2", "k2", 20, 50f, 2f);

            var flushed = tracker.Flush(30);

            Assert.Equal(2, flushed.Count);
            Assert.All(flushed, c => Assert.Equal("run-end", c.Reason));
            Assert.All(flushed, c => Assert.False(c.Recovered));
            Assert.All(flushed, c => Assert.Equal(-1, c.Episode.StrengthDays));
            Assert.Empty(tracker.Open());
        }

        [Fact]
        public void Update_of_an_unknown_hero_does_nothing()
        {
            Assert.Null(new PartyRecoveryTracker().Update("h9", 1, 1f, 1f, true));
        }
    }
}
