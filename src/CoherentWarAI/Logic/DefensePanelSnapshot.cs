using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>One enemy force the realm knows about near a fief, as the sighting network reports it.</summary>
    public sealed class KnownEnemyGroup
    {
        public KnownEnemyGroup(string name, float strength, float distance)
        {
            Name = name;
            Strength = strength;
            Distance = distance;
        }

        /// <summary>Leader or party name.</summary>
        public string Name { get; }

        /// <summary>Estimated strength; for an army leader the whole army's.</summary>
        public float Strength { get; }

        /// <summary>Map distance from the fief to where the force was last seen.</summary>
        public float Distance { get; }
    }

    /// <summary>
    /// Plain facts about one player fief for the defense panel, filled by the engine-side
    /// builder and read by <see cref="DefensePanelPlanner"/>. No engine types.
    /// </summary>
    public sealed class DefensePanelSnapshot
    {
        public string SettlementName { get; set; } = string.Empty;

        /// <summary>See <see cref="GarrisonPlanner.ActiveThreat"/>; a siege reads as the cap.</summary>
        public float ActiveThreat { get; set; }

        public bool UnderSiege { get; set; }

        /// <summary>Enemy forces known to the realm near the fief (may be empty).</summary>
        public IReadOnlyList<KnownEnemyGroup> KnownEnemies { get; set; } = new KnownEnemyGroup[0];

        public float GarrisonStrength { get; set; }

        public float MilitiaStrength { get; set; }

        /// <summary>Strength the garrison should have: vanilla ideal times our multiplier.</summary>
        public float TargetStrength { get; set; }

        /// <summary>Vanilla ideal strength before our multiplier (for the reasoning line).</summary>
        public float VanillaIdealStrength { get; set; }

        /// <summary>Our multiplier on the vanilla ideal (border, gateway, threat).</summary>
        public float TargetMultiplier { get; set; } = 1f;

        /// <summary>Whether the garrison has a wage limit set (vanilla: limit differs from the maximum).</summary>
        public bool HasWageLimit { get; set; }

        /// <summary>The garrison wage limit in gold per day; meaningful only with <see cref="HasWageLimit"/>.</summary>
        public int WageLimit { get; set; }

        /// <summary>Garrison strength the wage limit pays for, in the units of <see cref="TargetStrength"/>.</summary>
        public float WageLimitStrength { get; set; }

        /// <summary>Daily troop XP from the border drill (slice G2), 0 when none applies.</summary>
        public int DrillXp { get; set; }

        /// <summary>Gold per day the drill adds to the garrison wage.</summary>
        public int DrillGoldPerDay { get; set; }

        /// <summary>Wage surcharge of the drill in whole percent (the share the wage model uses).</summary>
        public int DrillWagePercent { get; set; }

        public bool PatrolEnabled { get; set; }

        /// <summary>Whether a patrol detachment is out right now.</summary>
        public bool DetachmentOut { get; set; }

        /// <summary>Men in the detachment that is out (0 when none).</summary>
        public int DetachmentMen { get; set; }

        /// <summary>Hours the detachment has been out (0 when none).</summary>
        public float DetachmentHours { get; set; }
    }
}
