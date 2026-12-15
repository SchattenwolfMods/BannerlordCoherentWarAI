using System;

namespace CoherentWarAI.Logic
{
    /// <summary>Why a garrison detachment on patrol should stop.</summary>
    public enum GuardPatrolEndReason
    {
        None,
        TimeUp,
        ThreatGone,
        Weakened,
        HomeBesieged,
        HomeLost,
        RealmHasNoFortress,
    }

    /// <summary>Where a finished detachment goes.</summary>
    public enum GuardPatrolDestination
    {
        /// <summary>Keep patrolling.</summary>
        None,
        /// <summary>Back to the home fortress, merge into its garrison.</summary>
        Home,
        /// <summary>Nearest other own fortress, join its garrison.</summary>
        NearestOwnFortress,
        /// <summary>Dissolve the party.</summary>
        Disband,
    }

    public struct GuardPatrolDecision
    {
        public GuardPatrolEndReason Reason;
        public GuardPatrolDestination Destination;
    }

    /// <summary>
    /// Engine-free planner for garrison detachments on patrol (slice G1-b). The
    /// constants are documented defaults; the engine layer feeds MCM values in.
    /// </summary>
    public static class GuardPatrolPlanner
    {
        public const float DefaultBandLow = 0.15f;
        public const float DefaultBandHigh = 0.8f;
        public const float DefaultMaxGarrisonShare = 0.30f;
        public const float DefaultTargetSizeShare = 0.60f;
        public const int DefaultMinDetachment = 20;
        /// <summary>Vanilla minimum garrison, castle (see G1-vanilla-facts note).</summary>
        public const int VanillaMinimumCastle = 25;
        /// <summary>Vanilla minimum garrison, town (see G1-vanilla-facts note).</summary>
        public const int VanillaMinimumTown = 50;
        public const int DefaultMaxPerFortress = 1;
        public const int DefaultRealmCapFloor = 2;
        public const int DefaultRealmCapDivisor = 3;
        public const int DefaultMapCap = 30;
        public const float DefaultMaxHours = 24f;
        public const float DefaultThreatGone = 0.05f;
        public const float DefaultWeakenedFraction = 0.5f;

        /// <summary>
        /// Rule 1: dispatch only with a hostile neighbour and a threat inside the
        /// band [low, high] (both ends inclusive). Never at parity or above, never under siege, never when
        /// the feature (or the player's per-fief switch) is off.
        /// </summary>
        public static bool ShouldDispatch(bool enabled, bool hasHostileNeighbor, bool underSiege,
            float activeThreat, float bandLow = DefaultBandLow, float bandHigh = DefaultBandHigh)
        {
            if (!enabled || !hasHostileNeighbor || underSiege || float.IsNaN(activeThreat))
            {
                return false;
            }

            return activeThreat >= bandLow && activeThreat <= bandHigh && activeThreat < 1f;
        }

        /// <summary>
        /// A band with low above high is a settings mistake: false, and the defaults come out.
        /// </summary>
        public static bool NormalizeBand(float low, float high, out float bandLow, out float bandHigh)
        {
            if (float.IsNaN(low) || float.IsNaN(high) || low > high)
            {
                bandLow = DefaultBandLow;
                bandHigh = DefaultBandHigh;
                return false;
            }
            bandLow = low;
            bandHigh = high;
            return true;
        }

        /// <summary>Rule 2: minimum crew = max(vanilla minimum, share of our target size).</summary>
        public static int MinimumCrew(int vanillaMinimum, int targetSize, float targetShare = DefaultTargetSizeShare)
        {
            int fromTarget = (int)Math.Ceiling(Math.Max(0, targetSize) * Math.Max(0f, targetShare));
            return Math.Max(Math.Max(0, vanillaMinimum), fromTarget);
        }

        /// <summary>
        /// Rule 2: men to detach = min(share of garrison, surplus over minimum crew);
        /// zero below the floor.
        /// </summary>
        public static int DetachmentSize(int garrisonSize, int vanillaMinimum, int targetSize,
            float maxShare = DefaultMaxGarrisonShare, float targetShare = DefaultTargetSizeShare,
            int minDetachment = DefaultMinDetachment)
        {
            if (garrisonSize <= 0)
            {
                return 0;
            }

            int byShare = (int)Math.Floor(garrisonSize * Math.Max(0f, maxShare));
            int surplus = garrisonSize - MinimumCrew(vanillaMinimum, targetSize, targetShare);
            int size = Math.Min(byShare, surplus);
            return size < minDetachment ? 0 : size;
        }

        /// <summary>Rule 3: per-realm simultaneous cap, max(2, borderFortresses / 3).</summary>
        public static int RealmCap(int borderFortresses, int floor = DefaultRealmCapFloor,
            int divisor = DefaultRealmCapDivisor)
        {
            return Math.Max(floor, Math.Max(0, borderFortresses) / Math.Max(1, divisor));
        }

        /// <summary>Rule 3: one per fortress, per realm cap, map-wide cap.</summary>
        public static bool CapsAllow(int activeAtFortress, int activeInRealm, int borderFortresses,
            int activeOnMap, int mapCap = DefaultMapCap, int maxPerFortress = DefaultMaxPerFortress)
        {
            return activeAtFortress < maxPerFortress
                && activeInRealm < RealmCap(borderFortresses)
                && activeOnMap < mapCap;
        }

        /// <summary>
        /// Rules 5, 6, 8: decide whether and where a detachment on patrol ends.
        /// Priority: home lost, home besieged, weakened, time up, threat gone.
        /// <paramref name="hasOtherOwnFortress"/> means another own fortress besides
        /// the home one exists and is reachable (not besieged; the destination for rules
        /// 6 and 8). <paramref name="realmOwnsAnyFortress"/> says whether the realm owns
        /// any fortress at all, besieged or not. A besieged home without a reachable
        /// fortress does not end the patrol; a lost home without one disbands the party
        /// only when the realm owns no fortress at all - if they are merely all besieged,
        /// the party stays out (destination None) and is re-evaluated later.
        /// </summary>
        public static GuardPatrolDecision Evaluate(float elapsedHours, float activeThreat,
            int currentStrength, int startStrength, bool homeBesieged, bool homeLost,
            bool hasOtherOwnFortress, float maxHours = DefaultMaxHours,
            float threatGone = DefaultThreatGone, float weakenedFraction = DefaultWeakenedFraction,
            bool realmOwnsAnyFortress = false)
        {
            if (homeLost)
            {
                if (hasOtherOwnFortress)
                {
                    return Make(GuardPatrolEndReason.HomeLost, GuardPatrolDestination.NearestOwnFortress);
                }
                return realmOwnsAnyFortress
                    ? Make(GuardPatrolEndReason.HomeLost, GuardPatrolDestination.None)
                    : Make(GuardPatrolEndReason.RealmHasNoFortress, GuardPatrolDestination.Disband);
            }

            if (homeBesieged && hasOtherOwnFortress)
            {
                return Make(GuardPatrolEndReason.HomeBesieged, GuardPatrolDestination.NearestOwnFortress);
            }

            if (startStrength > 0 && currentStrength < startStrength * weakenedFraction)
            {
                return Make(GuardPatrolEndReason.Weakened, GuardPatrolDestination.Home);
            }

            if (elapsedHours >= maxHours)
            {
                return Make(GuardPatrolEndReason.TimeUp, GuardPatrolDestination.Home);
            }

            if (activeThreat < threatGone)
            {
                return Make(GuardPatrolEndReason.ThreatGone, GuardPatrolDestination.Home);
            }

            return Make(GuardPatrolEndReason.None, GuardPatrolDestination.None);
        }

        /// <summary>
        /// Rule 7: while a detachment is out, a lord may take at most the men above the
        /// minimum crew from the garrison (0 when the garrison is at or below it).
        /// </summary>
        public static int MaxTakeWhileDetachmentOut(int garrisonRegulars, int minimumCrew)
        {
            return Math.Max(0, garrisonRegulars - Math.Max(0, minimumCrew));
        }

        private static GuardPatrolDecision Make(GuardPatrolEndReason reason, GuardPatrolDestination dest)
        {
            return new GuardPatrolDecision { Reason = reason, Destination = dest };
        }
    }
}
