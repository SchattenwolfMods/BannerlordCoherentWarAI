using System.Globalization;

namespace CoherentWarAI.Logic
{
    /// <summary>One army of an encounter as the log names it.</summary>
    public sealed class ArmyEncounterParty
    {
        public string Name;
        public string Kingdom;
        public int Men;
        public string ArmyType;
        public string Role;
        public string Doing;
    }

    /// <summary>
    /// The log lines of an encounter of two enemy armies (T-0632). Vanilla only lets the leader of a
    /// defender army look for a fight (AiEngagePartyBehavior), so two armies on their way to a siege
    /// can pass each other; the lines say so. Engine-free so it is unit-tested.
    /// </summary>
    public static class ArmyEncounterText
    {
        public static string Start(ArmyEncounterParty a, ArmyEncounterParty b, float distance, float radius)
        {
            bool anyDefender = IsDefender(a) || IsDefender(b);
            return string.Format(CultureInfo.InvariantCulture,
                "{0} and {1} {2:F1} apart (search radius {3:F1}){4}",
                Describe(a), Describe(b), distance, radius,
                anyDefender ? string.Empty : "; neither is a defender army, so vanilla lets neither look for a fight");
        }

        public static string End(string nameA, string nameB, ArmyEncounter encounter)
        {
            string outcome;
            switch (encounter.End)
            {
                case "gone":
                    outcome = encounter.Battle ? "fought, then an army was gone" : "ended without battle, an army was gone";
                    break;
                case "peace":
                    outcome = encounter.Battle ? "fought, then made peace" : "ended without battle by peace";
                    break;
                case "open":
                    outcome = encounter.Battle ? "fought, still close at the end of the session" : "no battle yet, still close at the end of the session";
                    break;
                default:
                    outcome = encounter.Battle ? "fought" : "passed without battle";
                    break;
            }

            return string.Format(CultureInfo.InvariantCulture, "{0} and {1}: {2} (closest {3:F1}, {4:F0} h)",
                nameA, nameB, outcome, encounter.MinDistance, encounter.DurationHours);
        }

        private static bool IsDefender(ArmyEncounterParty p)
        {
            return p != null && string.Equals(p.ArmyType, "Defender", System.StringComparison.OrdinalIgnoreCase);
        }

        private static string Describe(ArmyEncounterParty p)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} ({1}, {2} men, {3} army, {4}, {5})",
                p.Name, p.Kingdom, p.Men, (p.ArmyType ?? "?").ToLowerInvariant(), p.Role, p.Doing);
        }
    }
}
