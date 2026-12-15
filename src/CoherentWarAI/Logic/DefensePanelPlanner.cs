using System;

namespace CoherentWarAI.Logic
{
    /// <summary>How hard a fief is pressed, from calm to besieged.</summary>
    public enum DefenseThreatLevel
    {
        Calm,
        Watchful,
        Threatened,
        Severe,
        Besieged,
    }

    /// <summary>The single piece of advice the panel gives.</summary>
    public enum DefenseRecommendation
    {
        /// <summary>The fief is under siege.</summary>
        UnderSiege,

        /// <summary>The wage limit pays for less garrison than the target.</summary>
        RaiseWageLimit,

        /// <summary>Enemy at the gate: keep the garrison and any lords here.</summary>
        HoldTroops,

        /// <summary>The garrison is below its target and the wage limit is no obstacle.</summary>
        Recruit,

        /// <summary>Quiet and fully manned: troops may take the field.</summary>
        CalmTroopsMayLeave,
    }

    /// <summary>What the panel shows, derived from a <see cref="DefensePanelSnapshot"/>.</summary>
    public sealed class DefensePanelView
    {
        public DefenseThreatLevel ThreatLevel { get; set; }

        /// <summary>The raw active threat the level was derived from.</summary>
        public float ThreatValue { get; set; }

        /// <summary>Garrison plus militia strength.</summary>
        public float OwnStrength { get; set; }

        /// <summary>Sum of the known enemy strengths near the fief.</summary>
        public float EnemyStrength { get; set; }

        /// <summary>Bar fill 0..1 for our side; the larger side fills its bar.</summary>
        public float OwnBar { get; set; }

        /// <summary>Bar fill 0..1 for the known enemy.</summary>
        public float EnemyBar { get; set; }

        public int ActualStrength { get; set; }

        public int TargetStrength { get; set; }

        /// <summary>Actual over target 0..1 (1 when there is no target).</summary>
        public float TargetFill { get; set; }

        public bool HasWageLimit { get; set; }

        public int WageLimit { get; set; }

        /// <summary>Strength the wage limit pays for (rounded); equals the target when there is no limit.</summary>
        public int WageLimitStrength { get; set; }

        public DefenseRecommendation Recommendation { get; set; }

        public int DrillXp { get; set; }

        public int DrillGoldPerDay { get; set; }

        public int DrillWagePercent { get; set; }

        public bool PatrolEnabled { get; set; }

        public bool DetachmentOut { get; set; }

        public int DetachmentMen { get; set; }

        /// <summary>Whole hours the detachment has been out.</summary>
        public int DetachmentHours { get; set; }
    }

    /// <summary>
    /// Engine-free rules of the defense panel (slice G3): threat band, the two strength
    /// bars, the target fill and the one recommendation.
    /// </summary>
    public static class DefensePanelPlanner
    {
        // Active threat is hostile strength over defence strength (1 = enemy matches
        // the defence), capped by the garrison threat cap. Lower bound inclusive.
        public const float WatchfulFrom = 0.1f;
        public const float ThreatenedFrom = 0.5f;
        public const float SevereFrom = 1.0f;

        /// <summary>Garrison below this share of its target is worth recruiting for.</summary>
        public const float RecruitBelowTargetShare = 0.9f;

        /// <summary>Same conversion vanilla uses to turn a wage limit into garrison strength.</summary>
        public const float VanillaWageLimitStrengthDivisor = 1.5f;

        /// <summary>Campaign hours in one day.</summary>
        public const float HoursPerDay = 24f;

        /// <summary>
        /// Map distance as days of travel for a party moving at the given speed (map units per
        /// hour, vanilla's average lord party speed). 0 when either input is not positive.
        /// </summary>
        public static float TravelDays(float distance, float speedPerHour)
        {
            if (distance <= 0f || speedPerHour <= 0f)
            {
                return 0f;
            }
            return Finite(distance / (speedPerHour * HoursPerDay));
        }

        /// <summary>Threat band: below 0.1 Calm, 0.1 Watchful, 0.5 Threatened, 1.0 Severe; a siege overrides.</summary>
        public static DefenseThreatLevel ThreatLevel(float activeThreat, bool underSiege)
        {
            if (underSiege)
            {
                return DefenseThreatLevel.Besieged;
            }
            float threat = Finite(activeThreat);
            if (threat >= SevereFrom)
            {
                return DefenseThreatLevel.Severe;
            }
            if (threat >= ThreatenedFrom)
            {
                return DefenseThreatLevel.Threatened;
            }
            return threat >= WatchfulFrom ? DefenseThreatLevel.Watchful : DefenseThreatLevel.Calm;
        }

        /// <summary>
        /// Two bar fractions: the stronger side fills its bar, the other is proportional.
        /// Both zero when neither side has any strength.
        /// </summary>
        public static void Bars(float own, float enemy, out float ownBar, out float enemyBar)
        {
            float o = Math.Max(0f, Finite(own));
            float e = Math.Max(0f, Finite(enemy));
            float max = Math.Max(o, e);
            if (max <= 0f)
            {
                ownBar = 0f;
                enemyBar = 0f;
                return;
            }
            ownBar = Clamp01(o / max);
            enemyBar = Clamp01(e / max);
        }

        /// <summary>Garrison strength a wage limit pays for, given the average wage per unit of strength.</summary>
        public static float WageLimitStrength(int wageLimit, float averageWage)
        {
            if (wageLimit <= 0 || averageWage <= 0f)
            {
                return 0f;
            }
            return wageLimit / averageWage / VanillaWageLimitStrengthDivisor;
        }

        /// <summary>NaN and +/-Infinity become 0, so no shown number can print as garbage.</summary>
        public static float Finite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }

        /// <summary>
        /// Gold per day the drill adds: the exact difference between the garrison wage with
        /// and without the surcharge (never negative).
        /// </summary>
        public static int DrillGoldPerDay(int wageWithSurcharge, int wageWithoutSurcharge)
        {
            return Math.Max(0, wageWithSurcharge - wageWithoutSurcharge);
        }

        /// <summary>
        /// The one recommendation, first match wins: siege; wage limit below the target
        /// while the garrison is short of it; enemy at the gate (threatened or worse);
        /// recruit when below 90 % of the target; otherwise calm.
        /// </summary>
        public static DefenseRecommendation Recommend(DefenseThreatLevel level, float actual, float target,
            bool hasWageLimit, float wageLimitStrength)
        {
            if (level == DefenseThreatLevel.Besieged)
            {
                return DefenseRecommendation.UnderSiege;
            }
            bool isShort = target > 0f && actual < target;
            if (isShort && hasWageLimit && wageLimitStrength < target)
            {
                return DefenseRecommendation.RaiseWageLimit;
            }
            if (level >= DefenseThreatLevel.Threatened)
            {
                return DefenseRecommendation.HoldTroops;
            }
            if (target > 0f && actual < target * RecruitBelowTargetShare)
            {
                return DefenseRecommendation.Recruit;
            }
            return DefenseRecommendation.CalmTroopsMayLeave;
        }

        public static DefensePanelView Plan(DefensePanelSnapshot snapshot)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            float own = Math.Max(0f, Finite(snapshot.GarrisonStrength)) + Math.Max(0f, Finite(snapshot.MilitiaStrength));
            float enemy = 0f;
            if (snapshot.KnownEnemies != null)
            {
                for (int i = 0; i < snapshot.KnownEnemies.Count; i++)
                {
                    enemy += Math.Max(0f, Finite(snapshot.KnownEnemies[i].Strength));
                }
            }

            DefenseThreatLevel level = ThreatLevel(snapshot.ActiveThreat, snapshot.UnderSiege);
            Bars(own, enemy, out float ownBar, out float enemyBar);

            float actual = Math.Max(0f, Finite(snapshot.GarrisonStrength));
            float target = Math.Max(0f, Finite(snapshot.TargetStrength));
            float limitStrength = snapshot.HasWageLimit ? Math.Max(0f, Finite(snapshot.WageLimitStrength)) : target;

            return new DefensePanelView
            {
                ThreatLevel = level,
                ThreatValue = Finite(snapshot.ActiveThreat),
                OwnStrength = own,
                EnemyStrength = enemy,
                OwnBar = ownBar,
                EnemyBar = enemyBar,
                ActualStrength = (int)Math.Round(actual, MidpointRounding.AwayFromZero),
                TargetStrength = (int)Math.Round(target, MidpointRounding.AwayFromZero),
                TargetFill = target <= 0f ? 1f : Clamp01(actual / target),
                HasWageLimit = snapshot.HasWageLimit,
                WageLimit = snapshot.WageLimit,
                WageLimitStrength = (int)Math.Round(limitStrength, MidpointRounding.AwayFromZero),
                Recommendation = Recommend(level, actual, target, snapshot.HasWageLimit, limitStrength),
                DrillXp = Math.Max(0, snapshot.DrillXp),
                DrillGoldPerDay = Math.Max(0, snapshot.DrillGoldPerDay),
                DrillWagePercent = Math.Max(0, snapshot.DrillWagePercent),
                PatrolEnabled = snapshot.PatrolEnabled,
                DetachmentOut = snapshot.DetachmentOut,
                DetachmentMen = snapshot.DetachmentOut ? Math.Max(0, snapshot.DetachmentMen) : 0,
                DetachmentHours = snapshot.DetachmentOut
                    ? (int)Math.Floor(Math.Max(0f, Finite(snapshot.DetachmentHours)))
                    : 0,
            };
        }

        private static float Clamp01(float value)
        {
            return value < 0f ? 0f : (value > 1f ? 1f : value);
        }
    }
}
