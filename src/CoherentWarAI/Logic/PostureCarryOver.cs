using System;
using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Which of yesterday's postures survive into today's registry.
    ///
    /// Up to v1.4.8 the posture was the party's own objective, so it stuck to the
    /// party until the next pass overwrote it. The v1.5.7 registry is rebuilt each
    /// day from that day's candidates only, so a party the pass skipped - typically
    /// one following someone else's army, which then disbands mid-day - would read
    /// Neutral for up to a day. Carrying its last posture over restores the old
    /// stickiness; the caller's predicate drops every party that is gone or no
    /// longer the mod's to steer, so nothing outlives its party.
    ///
    /// Generic over the key so it is unit-tested without the engine's party type.
    /// </summary>
    public static class PostureCarryOver
    {
        /// <summary>
        /// Adds to <paramref name="today"/> every posture from
        /// <paramref name="yesterday"/> whose party was not posted today but still
        /// <paramref name="keepsPosture"/>. Today's postures always win; Neutral is
        /// never carried, since a missing entry already reads Neutral.
        /// </summary>
        public static void CarryInto<TKey>(
            IDictionary<TKey, Posture> today,
            IEnumerable<KeyValuePair<TKey, Posture>> yesterday,
            Func<TKey, bool> keepsPosture)
        {
            foreach (KeyValuePair<TKey, Posture> entry in yesterday)
            {
                if (entry.Value == Posture.Neutral || today.ContainsKey(entry.Key))
                {
                    continue;
                }
                if (keepsPosture(entry.Key))
                {
                    today[entry.Key] = entry.Value;
                }
            }
        }
    }
}
