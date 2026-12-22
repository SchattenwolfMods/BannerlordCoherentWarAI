using System.Collections.Generic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// How long a lord's party needs to recover from a lost battle. One open episode per hero; the baseline
    /// is the party before the first defeat of the episode, further defeats only count. Milestones:
    /// strength (>= <see cref="StrengthShare"/> of the baseline) and full (that and the baseline mean troop
    /// tier). Engine-free (unit-tested).
    /// </summary>
    internal sealed class PartyRecoveryTracker
    {
        public const float StrengthShare = 0.8f;

        public sealed class Episode
        {
            public string Hero;
            public string Kingdom;
            public double LossDay;
            public float Strength;
            public float MeanTier;
            public int Losses;

            // Days from the first defeat until the strength milestone was first reached; -1 = not yet.
            public double StrengthDays = -1;
        }

        public sealed class Closed
        {
            public Episode Episode;
            public bool Recovered;
            public string Reason; // null when recovered
            public double Days;

            public double FullDays
            {
                get { return Recovered ? Days : -1; }
            }
        }

        private readonly Dictionary<string, Episode> _open = new Dictionary<string, Episode>();

        /// <summary>A copy, so the caller may update episodes while iterating.</summary>
        public List<Episode> Open()
        {
            return new List<Episode>(_open.Values);
        }

        public void Loss(string hero, string kingdom, double day, float strength, float meanTier)
        {
            Episode e;
            if (!_open.TryGetValue(hero, out e))
            {
                // All wounded at the snapshot (the estimate leaves them out): there is nothing to recover to.
                if (strength <= 0f)
                {
                    return;
                }

                e = new Episode { Hero = hero, Kingdom = kingdom, LossDay = day, Strength = strength, MeanTier = meanTier };
                _open[hero] = e;
            }

            e.Losses++;
        }

        /// <summary>The hero's party today (0/0 without one); returns the episode if this closed it, else null.</summary>
        public Closed Update(string hero, double day, float strength, float meanTier, bool dead)
        {
            Episode e;
            if (!_open.TryGetValue(hero, out e))
            {
                return null;
            }

            if (dead)
            {
                return Close(e, day, false, "dead");
            }

            if (strength < StrengthShare * e.Strength)
            {
                return null;
            }

            if (e.StrengthDays < 0)
            {
                e.StrengthDays = day - e.LossDay;
            }

            return meanTier >= e.MeanTier ? Close(e, day, true, null) : null;
        }

        /// <summary>End of the run: every open episode is censored.</summary>
        public List<Closed> Flush(double day)
        {
            var closed = new List<Closed>();
            foreach (Episode e in Open())
            {
                closed.Add(Close(e, day, false, "run-end"));
            }

            return closed;
        }

        private Closed Close(Episode e, double day, bool recovered, string reason)
        {
            _open.Remove(e.Hero);
            return new Closed { Episode = e, Recovered = recovered, Reason = reason, Days = day - e.LossDay };
        }
    }
}
