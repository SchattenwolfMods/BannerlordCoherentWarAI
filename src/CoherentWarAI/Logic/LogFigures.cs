using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// The mean of each score factor over a day, for the daily summary of the detailed log: a
    /// factor that averages 1.00 did nothing on the whole, one far from 1.00 is the weight to
    /// look at. Engine-free so it is unit-tested; callers serialise access themselves.
    /// </summary>
    public sealed class FactorMeans
    {
        private readonly List<string> _order = new List<string>();
        private readonly Dictionary<string, double> _sum = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _count = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Adds one observed value of <paramref name="factor"/>.</summary>
        public void Add(string factor, float value)
        {
            if (!_sum.ContainsKey(factor))
            {
                _order.Add(factor);
                _sum[factor] = 0d;
                _count[factor] = 0;
            }
            _sum[factor] += value;
            _count[factor]++;
        }

        /// <summary>Forgets every observation.</summary>
        public void Clear()
        {
            _order.Clear();
            _sum.Clear();
            _count.Clear();
        }

        /// <summary>
        /// One line, e.g. "factor means today (x1.00 = no effect): overkill x0.93 over 120, front x1.02 over 120";
        /// says so when nothing was scored.
        /// </summary>
        public string Line()
        {
            if (_order.Count == 0)
            {
                return "factor means today: nothing scored";
            }

            StringBuilder text = new StringBuilder("factor means today (x1.00 = no effect): ");
            for (int i = 0; i < _order.Count; i++)
            {
                string factor = _order[i];
                if (i > 0)
                {
                    text.Append(", ");
                }
                text.Append(factor).Append(" x")
                    .Append((_sum[factor] / _count[factor]).ToString("0.00", CultureInfo.InvariantCulture))
                    .Append(" over ").Append(_count[factor].ToString(CultureInfo.InvariantCulture));
            }
            return text.ToString();
        }
    }

    /// <summary>Number and phrase formats the detailed log shares.</summary>
    public static class LogFigures
    {
        /// <summary>
        /// A value in steps of 0.1 (plain rounding, halves away from zero), invariant culture. The
        /// dedup signature of a table uses it, so a value that merely drifts does not make the
        /// table new but a move of a tenth or more does.
        /// </summary>
        public static string Tenth(float value)
        {
            return ((float)Math.Round(value, 1, MidpointRounding.AwayFromZero)).ToString("0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>The baseline line of one realm: the odds it typically fights at, which overkill is measured from.</summary>
        public static string Baseline(string realm, float typicalRatio)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "baseline {0}: typically fights at {1:F2}:1, overkill is measured from there", realm, typicalRatio);
        }
    }
}
