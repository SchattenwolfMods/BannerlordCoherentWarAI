using System;
using System.Collections.Generic;
using System.Globalization;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Collects what the compact log summarises instead of writing line by line, and
    /// turns it into the weekly "week in review" lines.
    ///
    /// Holds only strings and numbers - never engine objects - so a digest left over
    /// from a finished campaign cannot keep its object graph alive. All formatting is
    /// invariant-culture: the log is read by tools that expect a decimal point.
    /// Engine-free so it is unit-tested.
    /// </summary>
    public sealed class LogDigest
    {
        private sealed class PostureSum
        {
            public string Realm;
            public int Samples;
            public long Parties;
            public int Wars;
            public double Threat;
            public long MayAttack;
            public long Defend;
        }

        private readonly List<PostureSum> _postures = new List<PostureSum>();

        private int _effectDays;
        private long _scored;
        private long _floored;
        private long _overkill;
        private long _lessThanCertain;
        private long _pursuitHeld;
        private long _rescued;
        private long _overlooked;

        private int _drillGrants;
        private readonly HashSet<string> _drillFiefs = new HashSet<string>(StringComparer.Ordinal);
        private double _drillXpSum;
        private int _drillXpMax;
        private double _drillGatewaySum;
        private int _drillAtGatewayZero;

        private int _navalOrders;
        private readonly HashSet<string> _navalLords = new HashSet<string>(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _navalDrops = new SortedDictionary<string, int>(StringComparer.Ordinal);

        private int _patrolsDispatched;
        private int _patrolEngagements;
        private int _patrolsMerged;
        private long _patrolMenBack;
        private readonly SortedDictionary<string, int> _patrolEndings = new SortedDictionary<string, int>(StringComparer.Ordinal);

        /// <summary>True when nothing has been collected since the last <see cref="Clear"/>.</summary>
        public bool IsEmpty =>
            _postures.Count == 0 && _effectDays == 0 && _drillGrants == 0 && _navalOrders == 0
            && _navalDrops.Count == 0 && _patrolsDispatched == 0 && _patrolEngagements == 0
            && _patrolsMerged == 0 && _patrolEndings.Count == 0;

        /// <summary>Forgets everything collected.</summary>
        public void Clear()
        {
            _postures.Clear();
            _effectDays = 0;
            _scored = _floored = _overkill = _lessThanCertain = _pursuitHeld = _rescued = _overlooked = 0;
            _drillGrants = 0;
            _drillFiefs.Clear();
            _drillXpSum = 0;
            _drillXpMax = 0;
            _drillGatewaySum = 0;
            _drillAtGatewayZero = 0;
            _navalOrders = 0;
            _navalLords.Clear();
            _navalDrops.Clear();
            _patrolsDispatched = 0;
            _patrolEngagements = 0;
            _patrolsMerged = 0;
            _patrolMenBack = 0;
            _patrolEndings.Clear();
        }

        /// <summary>One realm's posture line of one day.</summary>
        public void AddPosture(string realm, int parties, int wars, float threat, int mayAttack, int defend)
        {
            PostureSum sum = null;
            foreach (PostureSum candidate in _postures)
            {
                if (candidate.Realm == realm)
                {
                    sum = candidate;
                    break;
                }
            }
            if (sum == null)
            {
                sum = new PostureSum { Realm = realm };
                _postures.Add(sum);
            }
            sum.Samples++;
            sum.Parties += parties;
            sum.Wars = wars;
            sum.Threat += threat;
            sum.MayAttack += mayAttack;
            sum.Defend += defend;
        }

        /// <summary>One day's tally of what the weights did.</summary>
        public void AddEffectDay(int scored, int floored, int overkillDamped, int lessThanCertain,
            int pursuitHeld, int commitmentsRescued, int defendersOverlooked)
        {
            _effectDays++;
            _scored += scored;
            _floored += floored;
            _overkill += overkillDamped;
            _lessThanCertain += lessThanCertain;
            _pursuitHeld += pursuitHeld;
            _rescued += commitmentsRescued;
            _overlooked += defendersOverlooked;
        }

        /// <summary>One border-drill grant: the fief, the XP and its gateway rating.</summary>
        public void AddDrill(string fief, int xp, float gateway)
        {
            _drillGrants++;
            _drillFiefs.Add(fief ?? string.Empty);
            _drillXpSum += xp;
            if (xp > _drillXpMax)
            {
                _drillXpMax = xp;
            }
            _drillGatewaySum += gateway;
            if (gateway <= 0f)
            {
                _drillAtGatewayZero++;
            }
        }

        /// <summary>A naval patrol order given to one lord.</summary>
        public void AddNavalOrder(string lord)
        {
            _navalOrders++;
            _navalLords.Add(lord ?? string.Empty);
        }

        /// <summary>A naval patrol dropped, with the reason it was dropped.</summary>
        public void AddNavalDrop(string reason)
        {
            Increment(_navalDrops, reason);
        }

        public void AddPatrolDispatched()
        {
            _patrolsDispatched++;
        }

        public void AddPatrolEngagement()
        {
            _patrolEngagements++;
        }

        /// <summary>A patrol merged back into its fortress, with the men that came back.</summary>
        public void AddPatrolMerged(int menBack)
        {
            _patrolsMerged++;
            _patrolMenBack += menBack;
        }

        /// <summary>A patrol that ended, with the reason it ended.</summary>
        public void AddPatrolEnded(string reason)
        {
            Increment(_patrolEndings, reason);
        }

        /// <summary>The summary lines for what was collected; empty when <see cref="IsEmpty"/>.</summary>
        public List<string> Lines()
        {
            List<string> lines = new List<string>();

            foreach (PostureSum sum in _postures)
            {
                double n = sum.Samples;
                lines.Add(string.Format(CultureInfo.InvariantCulture,
                    "posture {0}: {1:F1} parties, {2} war(s), {3} threatened, {4:F1} may attack, {5:F1} defend (average of {6} day(s))",
                    sum.Realm, sum.Parties / n, sum.Wars, Percent(sum.Threat / n), sum.MayAttack / n, sum.Defend / n, sum.Samples));
            }

            if (_effectDays > 0)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture,
                    "effect: {0} offensive targets scored over {1} day(s); {2} at the score floor, {3} overkill-damped, {4} less than certain",
                    _scored, _effectDays, Percent(Share(_floored, _scored)), Percent(Share(_overkill, _scored)), Percent(Share(_lessThanCertain, _scored))));
                lines.Add(string.Format(CultureInfo.InvariantCulture,
                    "effect: pursuit held {0}, commitments rescued {1}, defenders vanilla overlooked {2}",
                    _pursuitHeld, _rescued, _overlooked));
            }

            if (_drillGrants > 0)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture,
                    "drill: {0} grants at {1} fief(s), XP average {2:F1} max {3}, gateway average {4:F2}, {5} at gateway 0",
                    _drillGrants, _drillFiefs.Count, _drillXpSum / _drillGrants, _drillXpMax,
                    _drillGatewaySum / _drillGrants, Percent(Share(_drillAtGatewayZero, _drillGrants))));
            }

            if (_navalOrders > 0 || _navalDrops.Count > 0)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture,
                    "naval patrol: {0} order(s) to {1} lord(s); dropped: {2}",
                    _navalOrders, _navalLords.Count, Counts(_navalDrops)));
            }

            if (_patrolsDispatched > 0 || _patrolEngagements > 0 || _patrolsMerged > 0 || _patrolEndings.Count > 0)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture,
                    "guard patrols: {0} dispatched, {1} engagement(s), {2} merged ({3} men back); ended: {4}",
                    _patrolsDispatched, _patrolEngagements, _patrolsMerged, _patrolMenBack, Counts(_patrolEndings)));
            }

            return lines;
        }

        private static void Increment(SortedDictionary<string, int> counts, string key)
        {
            key = key ?? string.Empty;
            counts.TryGetValue(key, out int count);
            counts[key] = count + 1;
        }

        private static string Counts(SortedDictionary<string, int> counts)
        {
            if (counts.Count == 0)
            {
                return "none";
            }
            List<string> parts = new List<string>(counts.Count);
            foreach (KeyValuePair<string, int> pair in counts)
            {
                parts.Add(pair.Key + " " + pair.Value.ToString(CultureInfo.InvariantCulture));
            }
            return string.Join(", ", parts.ToArray());
        }

        /// <summary>"P0" is culture- and runtime-dependent ("20%" vs "20 %"); the log format is fixed instead.</summary>
        private static string Percent(double fraction)
        {
            return (fraction * 100.0).ToString("F0", CultureInfo.InvariantCulture) + "%";
        }

        private static double Share(long part, long whole)
        {
            return whole > 0 ? (double)part / whole : 0.0;
        }
    }
}
