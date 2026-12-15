using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>One naval patrol of the realm: the lord running it and the port it is anchored at ("" = a lane given as a point).</summary>
    public sealed class PatrolEntry
    {
        public PatrolEntry(string lordName, string portName)
        {
            LordName = lordName ?? string.Empty;
            PortName = portName ?? string.Empty;
        }

        public string LordName { get; private set; }

        public string PortName { get; private set; }
    }

    /// <summary>
    /// What the war situation window needs from the engine, as plain data: the player's own
    /// realm as its sighting network and command chain know it. Built by the engine side,
    /// turned into display rows by <see cref="WarSituationPlanner"/>.
    /// </summary>
    public sealed class WarSituationSnapshot
    {
        public string RealmName = string.Empty;

        /// <summary>Share of the realm's fortified area under threat, 0..1.</summary>
        public float ThreatShare;

        /// <summary>Lords of the realm with an army-capable party, and how many of them may attack now.</summary>
        public int LordCount;
        public int AttackersAllowed;

        /// <summary>The realm's primary enemy, or null when it has none.</summary>
        public string PrimaryEnemy;

        public List<string> OffenseHolders = new List<string>();
        public List<string> DefenseHolders = new List<string>();
        public List<string> NavalHolders = new List<string>();

        public List<ThreatenedFief<string>> ThreatenedFiefs = new List<ThreatenedFief<string>>();
        public List<KnownSighting> Sightings = new List<KnownSighting>();
        public List<PatrolEntry> Patrols = new List<PatrolEntry>();
    }
}
