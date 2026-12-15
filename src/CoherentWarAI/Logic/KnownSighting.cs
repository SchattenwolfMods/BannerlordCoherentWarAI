namespace CoherentWarAI.Logic
{
    /// <summary>
    /// A read-only copy of one enemy sighting a realm holds, for display and messages.
    /// Knowledge only: it carries what the realm's scouts reported, not the force's live state.
    /// </summary>
    public sealed class KnownSighting
    {
        public KnownSighting(string forceId, string name, bool isArmy, float strength, float x, float y, float ageHours)
        {
            ForceId = forceId;
            Name = name;
            IsArmy = isArmy;
            Strength = strength;
            X = x;
            Y = y;
            AgeHours = ageHours;
        }

        /// <summary>Stable id of the force: the army leader's or lone party's StringId.</summary>
        public string ForceId { get; private set; }

        public string Name { get; private set; }

        /// <summary>Whether the force was an army (several parties) when seen.</summary>
        public bool IsArmy { get; private set; }

        public float Strength { get; private set; }

        /// <summary>Position at the time of the sighting, not live.</summary>
        public float X { get; private set; }

        public float Y { get; private set; }

        public float AgeHours { get; private set; }
    }
}
