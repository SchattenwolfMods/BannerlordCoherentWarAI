using System;
using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>What <see cref="DecisionTracker.Observe"/> found about one decision.</summary>
    public enum DecisionVerdict
    {
        /// <summary>First time this subject is seen (or seen again after <see cref="DecisionTracker.Forget"/>).</summary>
        New,

        /// <summary>The subject's decision or reason differs from the last one.</summary>
        Changed,

        /// <summary>Same decision and reason as the last time; only counted.</summary>
        Repeated
    }

    /// <summary>The result of one observation.</summary>
    public struct DecisionObservation
    {
        public DecisionVerdict Verdict;

        /// <summary>The previous decision text when <see cref="Verdict"/> is <see cref="DecisionVerdict.Changed"/>, otherwise null.</summary>
        public string Previous;

        /// <summary>How often the previous decision was repeated before it changed (0 unless Changed).</summary>
        public int PreviousRepeats;

        /// <summary>How often the current decision has been repeated since it was first written.</summary>
        public int Repeats;

        /// <summary>True when the decision deserves its own log line: it is new or changed.</summary>
        public bool IsNews => Verdict != DecisionVerdict.Repeated;
    }

    /// <summary>One feature's decision counts since the last <see cref="DecisionTracker.TakeDayTally"/>.</summary>
    public sealed class DecisionTally
    {
        public string Feature;

        /// <summary>Every observation: new, changed and repeated.</summary>
        public int Decisions;

        /// <summary>The observations that were new or changed, i.e. the ones worth a log line.</summary>
        public int Changed;

        public int Repeated => Decisions - Changed;
    }

    /// <summary>
    /// Tells a decision that repeats unchanged from one that is new or changed, so the
    /// detailed log writes a line when a decision first appears or changes and only counts
    /// its repetitions. A decision is identified by its subject (a lord, party or
    /// settlement) and compared by its decision text plus its reason; the caller keeps
    /// numbers that merely drift (strength, distances) out of both, so they do not count as
    /// a change.
    ///
    /// Bounded: at most <c>capacity</c> subjects are remembered, the least recently seen
    /// quarter is dropped when it is full (a dropped subject reads as new again, which only
    /// costs one extra line). Holds strings and numbers only, so it cannot keep a finished
    /// campaign alive; <see cref="Clear"/> it per campaign. Not thread-safe: use it from the
    /// main thread only. Engine-free so it is unit-tested.
    /// </summary>
    public sealed class DecisionTracker
    {
        public const int DefaultCapacity = 4096;

        private sealed class Entry
        {
            public string Signature;
            public int Repeats;
            public long LastSeen;
        }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Dictionary<string, DecisionTally> _tallies = new Dictionary<string, DecisionTally>(StringComparer.Ordinal);
        private readonly int _capacity;
        private long _clock;

        public DecisionTracker(int capacity = DefaultCapacity)
        {
            if (capacity < 4)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "capacity must be at least 4");
            }
            _capacity = capacity;
        }

        /// <summary>Number of subjects currently remembered.</summary>
        public int Count => _entries.Count;

        /// <summary>
        /// Records one decision of <paramref name="subject"/> within <paramref name="feature"/>.
        /// <paramref name="decision"/> and <paramref name="reason"/> together decide whether it
        /// changed; neither may carry numbers that drift without meaning.
        /// </summary>
        public DecisionObservation Observe(string feature, string subject, string decision, string reason)
        {
            string key = Key(feature, subject);
            string signature = string.IsNullOrEmpty(reason) ? decision ?? string.Empty : decision + " | " + reason;
            _clock++;

            DecisionObservation result = new DecisionObservation();
            if (_entries.TryGetValue(key, out Entry entry))
            {
                entry.LastSeen = _clock;
                if (string.Equals(entry.Signature, signature, StringComparison.Ordinal))
                {
                    entry.Repeats++;
                    result.Verdict = DecisionVerdict.Repeated;
                    result.Repeats = entry.Repeats;
                }
                else
                {
                    result.Verdict = DecisionVerdict.Changed;
                    result.Previous = entry.Signature;
                    result.PreviousRepeats = entry.Repeats;
                    entry.Signature = signature;
                    entry.Repeats = 0;
                }
            }
            else
            {
                MakeRoom();
                _entries[key] = new Entry { Signature = signature, LastSeen = _clock };
                result.Verdict = DecisionVerdict.New;
            }

            DecisionTally tally = TallyFor(feature);
            tally.Decisions++;
            if (result.IsNews)
            {
                tally.Changed++;
            }
            return result;
        }

        /// <summary>Drops one subject, so its next decision counts as new again.</summary>
        public void Forget(string feature, string subject)
        {
            _entries.Remove(Key(feature, subject));
        }

        /// <summary>
        /// Drops every remembered subject but keeps the day's tallies: after this, whatever
        /// still holds is written once more. Used when a log part starts, so each part reads
        /// on its own.
        /// </summary>
        public void ForgetAll()
        {
            _entries.Clear();
        }

        /// <summary>Drops everything, tallies included. For a new campaign.</summary>
        public void Clear()
        {
            _entries.Clear();
            _tallies.Clear();
            _clock = 0;
        }

        /// <summary>Returns the tallies collected since the last call, ordered by feature, and starts afresh.</summary>
        public List<DecisionTally> TakeDayTally()
        {
            List<DecisionTally> taken = new List<DecisionTally>(_tallies.Values);
            taken.Sort((a, b) => string.CompareOrdinal(a.Feature, b.Feature));
            _tallies.Clear();
            return taken;
        }

        private DecisionTally TallyFor(string feature)
        {
            feature = feature ?? string.Empty;
            if (!_tallies.TryGetValue(feature, out DecisionTally tally))
            {
                tally = new DecisionTally { Feature = feature };
                _tallies[feature] = tally;
            }
            return tally;
        }

        private static string Key(string feature, string subject)
        {
            return (feature ?? string.Empty) + "\u001f" + (subject ?? string.Empty);
        }

        /// <summary>Drops the least recently seen quarter when the table is full.</summary>
        private void MakeRoom()
        {
            if (_entries.Count < _capacity)
            {
                return;
            }

            List<KeyValuePair<string, Entry>> byAge = new List<KeyValuePair<string, Entry>>(_entries);
            byAge.Sort((a, b) => a.Value.LastSeen.CompareTo(b.Value.LastSeen));
            int drop = Math.Max(1, _capacity / 4);
            for (int i = 0; i < drop && i < byAge.Count; i++)
            {
                _entries.Remove(byAge[i].Key);
            }
        }
    }
}
