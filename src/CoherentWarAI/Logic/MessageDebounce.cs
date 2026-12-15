using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Lets a war message through at most once per cause and time window, so a
    /// siege or a lingering army does not repeat itself every hour. Engine-free:
    /// the caller supplies the clock (game hours) and the cause key (army or fief id).
    /// </summary>
    public sealed class MessageDebounce<TKey>
    {
        /// <summary>Once per cause per 24 game hours.</summary>
        public const float DefaultWindowHours = 24f;

        private readonly float _windowHours;
        private readonly Dictionary<TKey, float> _lastAnnounced = new Dictionary<TKey, float>();
        private float _graceUntilHours = float.NegativeInfinity;

        /// <summary>
        /// Until <paramref name="untilHours"/> causes are only recorded, never announced. Used
        /// after a load, when the table is empty and everything already running would
        /// otherwise be announced as news in the first hour.
        /// </summary>
        public void BeginGrace(float untilHours)
        {
            _graceUntilHours = untilHours;
        }

        public MessageDebounce(float windowHours = DefaultWindowHours)
        {
            _windowHours = windowHours;
        }

        /// <summary>
        /// True when the cause may be announced now, and records it. A cause below
        /// <paramref name="minStrength"/> is not announced and does not use up its window,
        /// so it can still speak once it grows past the threshold.
        /// </summary>
        public bool TryAnnounce(TKey key, float nowHours, float strength, float minStrength)
        {
            if (strength < minStrength)
            {
                return false;
            }
            if (_lastAnnounced.TryGetValue(key, out float last) && nowHours - last < _windowHours)
            {
                return false;
            }
            _lastAnnounced[key] = nowHours;
            return nowHours >= _graceUntilHours;
        }

        /// <summary>Forgets causes whose window has passed, so the table does not grow without bound.</summary>
        public void Prune(float nowHours)
        {
            List<TKey> expired = null;
            foreach (KeyValuePair<TKey, float> entry in _lastAnnounced)
            {
                if (nowHours - entry.Value >= _windowHours)
                {
                    if (expired == null)
                    {
                        expired = new List<TKey>();
                    }
                    expired.Add(entry.Key);
                }
            }
            if (expired == null)
            {
                return;
            }
            for (int i = 0; i < expired.Count; i++)
            {
                _lastAnnounced.Remove(expired[i]);
            }
        }

        public int Count
        {
            get { return _lastAnnounced.Count; }
        }
    }
}
