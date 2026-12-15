using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>Why a fief counts as threatened.</summary>
    public enum FiefThreatReason
    {
        Siege,
        EnemyAtGate
    }

    /// <summary>A threatened fief with its reason and how hard it is threatened (0..1).</summary>
    public struct ThreatenedFief<TFief>
    {
        public readonly TFief Fief;
        public readonly FiefThreatReason Reason;
        public readonly float Threat;

        public ThreatenedFief(TFief fief, FiefThreatReason reason, float threat)
        {
            Fief = fief;
            Reason = reason;
            Threat = threat;
        }
    }

    /// <summary>Which fiefs to list as threatened, and in what order.</summary>
    public static class ThreatenedFiefs
    {
        /// <summary>
        /// Active threat (<see cref="PosturePlanner.FiefThreat"/>) from which an enemy
        /// counts as standing before the gate: half the fief's defence, so a listing
        /// does not wait until the enemy is already stronger than the garrison.
        /// </summary>
        public const float EnemyAtGateThreshold = 0.5f;

        /// <summary>
        /// Classifies one fief. A siege always counts; otherwise only an enemy at
        /// or above <see cref="EnemyAtGateThreshold"/> while the realm is at war.
        /// </summary>
        public static bool TryClassify(bool underSiege, bool atWar, float activeThreat, out FiefThreatReason reason, out float threat)
        {
            threat = PosturePlanner.FiefThreat(underSiege, atWar, activeThreat);
            if (underSiege)
            {
                reason = FiefThreatReason.Siege;
                return true;
            }
            reason = FiefThreatReason.EnemyAtGate;
            return threat >= EnemyAtGateThreshold;
        }

        /// <summary>Sieges first, then by descending threat. Stable for equal entries.</summary>
        public static void SortByUrgency<TFief>(List<ThreatenedFief<TFief>> fiefs)
        {
            // List.Sort is unstable; an insertion sort keeps equal entries in place and the list is short.
            for (int i = 1; i < fiefs.Count; i++)
            {
                ThreatenedFief<TFief> current = fiefs[i];
                int j = i - 1;
                while (j >= 0 && MoreUrgent(current, fiefs[j]))
                {
                    fiefs[j + 1] = fiefs[j];
                    j--;
                }
                fiefs[j + 1] = current;
            }
        }

        private static bool MoreUrgent<TFief>(ThreatenedFief<TFief> a, ThreatenedFief<TFief> b)
        {
            if (a.Reason != b.Reason)
            {
                return a.Reason == FiefThreatReason.Siege;
            }
            return a.Threat > b.Threat;
        }
    }

    /// <summary>Holds one list of threatened fiefs per key (realm) for one game day.</summary>
    public sealed class ThreatenedFiefCache<TKey, TFief>
    {
        private sealed class Entry
        {
            public int Day;
            public List<ThreatenedFief<TFief>> Fiefs;
        }

        private readonly Dictionary<TKey, Entry> _entries = new Dictionary<TKey, Entry>();

        public bool TryGet(TKey key, int day, out List<ThreatenedFief<TFief>> fiefs)
        {
            if (_entries.TryGetValue(key, out Entry entry) && entry.Day == day)
            {
                fiefs = entry.Fiefs;
                return true;
            }
            fiefs = null;
            return false;
        }

        public void Store(TKey key, int day, List<ThreatenedFief<TFief>> fiefs)
        {
            _entries[key] = new Entry { Day = day, Fiefs = fiefs };
        }

        public void Clear()
        {
            _entries.Clear();
        }
    }
}
