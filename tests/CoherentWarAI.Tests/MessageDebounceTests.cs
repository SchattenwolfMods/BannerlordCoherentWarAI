using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class MessageDebounceTests
    {
        [Fact]
        public void SameCauseWithinWindow_IsAnnouncedOnce()
        {
            var debounce = new MessageDebounce<string>();
            Assert.True(debounce.TryAnnounce("army", 100f, 500f, 0f));
            Assert.False(debounce.TryAnnounce("army", 101f, 500f, 0f));
            Assert.False(debounce.TryAnnounce("army", 123.9f, 500f, 0f));
        }

        [Fact]
        public void SameCauseAfterWindow_IsAnnouncedAgain()
        {
            var debounce = new MessageDebounce<string>();
            Assert.True(debounce.TryAnnounce("army", 100f, 500f, 0f));
            Assert.True(debounce.TryAnnounce("army", 124f, 500f, 0f));
        }

        [Fact]
        public void DifferentCauses_AreIndependent()
        {
            var debounce = new MessageDebounce<string>();
            Assert.True(debounce.TryAnnounce("a", 10f, 500f, 0f));
            Assert.True(debounce.TryAnnounce("b", 10f, 500f, 0f));
        }

        [Fact]
        public void BelowMinimumStrength_IsSilentAndKeepsItsWindow()
        {
            var debounce = new MessageDebounce<string>();
            Assert.False(debounce.TryAnnounce("army", 10f, 99f, 100f));
            Assert.Equal(0, debounce.Count);
            // Once it has grown past the threshold it may still speak at once.
            Assert.True(debounce.TryAnnounce("army", 11f, 100f, 100f));
        }

        [Fact]
        public void Prune_DropsOnlyExpiredCauses()
        {
            var debounce = new MessageDebounce<string>();
            debounce.TryAnnounce("old", 0f, 1f, 0f);
            debounce.TryAnnounce("new", 20f, 1f, 0f);
            debounce.Prune(25f);
            Assert.Equal(1, debounce.Count);
            Assert.False(debounce.TryAnnounce("new", 26f, 1f, 0f));
            Assert.True(debounce.TryAnnounce("old", 26f, 1f, 0f));
        }

        [Fact]
        public void CustomWindow_IsHonoured()
        {
            var debounce = new MessageDebounce<int>(6f);
            Assert.True(debounce.TryAnnounce(1, 0f, 1f, 0f));
            Assert.False(debounce.TryAnnounce(1, 5.9f, 1f, 0f));
            Assert.True(debounce.TryAnnounce(1, 6f, 1f, 0f));
        }

        [Fact]
        public void Grace_RecordsButDoesNotAnnounce_ThenWindowCountsFromRecording()
        {
            var debounce = new MessageDebounce<string>();
            debounce.BeginGrace(106f);
            Assert.False(debounce.TryAnnounce("siege", 100f, 1f, 0f));
            Assert.False(debounce.TryAnnounce("siege", 105f, 1f, 0f));
            Assert.Equal(1, debounce.Count);
            // Still the same running cause after the grace: not news, silent until its window ends.
            Assert.False(debounce.TryAnnounce("siege", 107f, 1f, 0f));
            // A cause first seen after the grace is announced.
            Assert.True(debounce.TryAnnounce("new", 107f, 1f, 0f));
        }

        [Fact]
        public void Grace_BelowMinimumStrength_IsNotRecorded()
        {
            var debounce = new MessageDebounce<string>();
            debounce.BeginGrace(10f);
            Assert.False(debounce.TryAnnounce("army", 1f, 50f, 100f));
            Assert.Equal(0, debounce.Count);
        }
    }
}
