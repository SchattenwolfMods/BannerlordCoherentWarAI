using System.Collections.Generic;
using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class DecisionTrackerTests
    {
        [Fact]
        public void FirstSight_IsNew_AndNews()
        {
            var tracker = new DecisionTracker();
            DecisionObservation seen = tracker.Observe("Posture", "lord_1", "attacks", "strong");
            Assert.Equal(DecisionVerdict.New, seen.Verdict);
            Assert.True(seen.IsNews);
        }

        [Fact]
        public void SameDecisionAndReason_IsRepeated_AndCounted()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Order", "lord_1", "patrol near Inveth", "");
            DecisionObservation second = tracker.Observe("Order", "lord_1", "patrol near Inveth", "");
            DecisionObservation third = tracker.Observe("Order", "lord_1", "patrol near Inveth", "");

            Assert.Equal(DecisionVerdict.Repeated, second.Verdict);
            Assert.False(second.IsNews);
            Assert.Equal(1, second.Repeats);
            Assert.Equal(2, third.Repeats);
        }

        [Fact]
        public void ChangedDecision_ReportsPreviousAndHowOftenItHeld()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Order", "lord_1", "patrol near Inveth", "");
            tracker.Observe("Order", "lord_1", "patrol near Inveth", "");
            tracker.Observe("Order", "lord_1", "patrol near Inveth", "");

            DecisionObservation changed = tracker.Observe("Order", "lord_1", "patrol near Razih", "");

            Assert.Equal(DecisionVerdict.Changed, changed.Verdict);
            Assert.Equal("patrol near Inveth", changed.Previous);
            Assert.Equal(2, changed.PreviousRepeats);
            Assert.Equal(0, changed.Repeats);
        }

        [Fact]
        public void ChangedReason_IsAChangeEvenWithTheSameDecision()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Focus", "Khuzait", "concentrates on Aserai", "7 borders");
            DecisionObservation changed = tracker.Observe("Focus", "Khuzait", "concentrates on Aserai", "0 borders");
            Assert.Equal(DecisionVerdict.Changed, changed.Verdict);
        }

        [Fact]
        public void AfterAChange_TheNewDecisionRepeatsFromZero()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Order", "lord_1", "A", "");
            tracker.Observe("Order", "lord_1", "B", "");
            DecisionObservation again = tracker.Observe("Order", "lord_1", "B", "");
            Assert.Equal(DecisionVerdict.Repeated, again.Verdict);
            Assert.Equal(1, again.Repeats);
        }

        [Fact]
        public void SubjectsAndFeatures_AreIndependent()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Order", "lord_1", "X", "");
            Assert.True(tracker.Observe("Order", "lord_2", "X", "").IsNews);
            Assert.True(tracker.Observe("Patrol", "lord_1", "X", "").IsNews);
        }

        [Fact]
        public void Forget_MakesTheNextDecisionNewAgain()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Patrol", "fort", "postponed", "");
            tracker.Forget("Patrol", "fort");
            Assert.Equal(DecisionVerdict.New, tracker.Observe("Patrol", "fort", "postponed", "").Verdict);
        }

        [Fact]
        public void ForgetAll_ReannouncesEverything_ButKeepsTheDayTally()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Order", "a", "X", "");
            tracker.Observe("Order", "b", "X", "");

            tracker.ForgetAll();

            Assert.Equal(0, tracker.Count);
            Assert.True(tracker.Observe("Order", "a", "X", "").IsNews);
            Assert.Equal(3, tracker.TakeDayTally()[0].Decisions);
        }

        [Fact]
        public void Clear_DropsEverything_TallyIncluded()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Order", "a", "X", "");
            tracker.Clear();
            Assert.Equal(0, tracker.Count);
            Assert.Empty(tracker.TakeDayTally());
            Assert.True(tracker.Observe("Order", "a", "X", "").IsNews);
        }

        [Fact]
        public void DayTally_CountsDecisionsAndNewOrChanged_PerFeature_ThenStartsAfresh()
        {
            var tracker = new DecisionTracker();
            tracker.Observe("Order", "a", "X", "");   // new
            tracker.Observe("Order", "a", "X", "");   // repeated
            tracker.Observe("Order", "a", "X", "");   // repeated
            tracker.Observe("Order", "a", "Y", "");   // changed
            tracker.Observe("Focus", "k", "A", "");   // new

            List<DecisionTally> tally = tracker.TakeDayTally();

            Assert.Equal(2, tally.Count);
            Assert.Equal("Focus", tally[0].Feature);
            Assert.Equal(1, tally[0].Decisions);
            Assert.Equal("Order", tally[1].Feature);
            Assert.Equal(4, tally[1].Decisions);
            Assert.Equal(2, tally[1].Changed);
            Assert.Equal(2, tally[1].Repeated);
            Assert.Empty(tracker.TakeDayTally());
        }

        [Fact]
        public void Memory_IsBounded_AndKeepsTheRecentlySeen()
        {
            var tracker = new DecisionTracker(100);
            tracker.Observe("Order", "keeper", "X", "");

            for (int i = 0; i < 10000; i++)
            {
                tracker.Observe("Order", "subject" + i, "X", "");
                // The keeper stays in use, so it must survive every eviction.
                tracker.Observe("Order", "keeper", "X", "");
            }

            Assert.True(tracker.Count <= 100, "count was " + tracker.Count);
            Assert.Equal(DecisionVerdict.Repeated, tracker.Observe("Order", "keeper", "X", "").Verdict);
        }

        [Fact]
        public void EvictedSubject_ReadsAsNewAgain()
        {
            var tracker = new DecisionTracker(8);
            tracker.Observe("Order", "first", "X", "");
            for (int i = 0; i < 20; i++)
            {
                tracker.Observe("Order", "other" + i, "X", "");
            }
            Assert.Equal(DecisionVerdict.New, tracker.Observe("Order", "first", "X", "").Verdict);
        }

        [Fact]
        public void NullParts_DoNotThrow()
        {
            var tracker = new DecisionTracker();
            Assert.True(tracker.Observe(null, null, null, null).IsNews);
            Assert.False(tracker.Observe(null, null, null, null).IsNews);
        }

        [Fact]
        public void TooSmallCapacity_IsRejected()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new DecisionTracker(1));
        }
    }
}
