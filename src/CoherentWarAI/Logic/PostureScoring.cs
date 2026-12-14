namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Engine-free mirror of the engine's <c>Army.ArmyTypes</c> mission kinds. Every
    /// value the engine may pass that is not a siege, raid or defence (Patrolling,
    /// the count sentinel, anything added later) maps to <see cref="Other"/>.
    /// </summary>
    public enum PostureMission
    {
        Besieger,
        Raider,
        Defender,
        Other
    }

    /// <summary>
    /// How a party's <see cref="Posture"/> steers target selection.
    ///
    /// Up to v1.4.8 the game read the party objective in three places, and the
    /// posture feature relied on all of them. v1.5.7 removed the objective, so these
    /// rules restore them on top of the target score model:
    /// <list type="number">
    /// <item><c>AiMilitaryBehavior.FindBestTargetAndItsValueForFaction</c> skipped
    /// sieges and raids for Defensive parties and defence for Aggressive ones
    /// (<see cref="ExcludesMission"/>).</item>
    /// <item><c>AiMilitaryBehavior.CalculateMilitaryBehaviorForSettlement</c> scaled the
    /// model's score by 1.2 when the mission's behavior matched the posture and by
    /// 0.8 otherwise. The behavior came from the mission: Defender = DefendSettlement,
    /// Besieger = BesiegeSettlement, Raider = RaidSettlement, anything else = Hold.</item>
    /// <item><c>DefaultTargetScoreCalculatingModel.GetTargetScoreForFaction</c> added a
    /// further 1.2 for a matching mission and nothing for a mismatch
    /// (<see cref="ObjectiveValueFactor"/>).</item>
    /// </list>
    /// <see cref="TargetScoreFactor"/> is the product of the last two, which is what
    /// the target search applied to every settlement it rated.
    ///
    /// Uses only <c>System</c> so it is unit-tested without a game install.
    /// </summary>
    public static class PostureScoring
    {
        /// <summary>Applied by both v1.4.8 rules when the mission fits the posture.</summary>
        public const float MatchingMissionFactor = 1.2f;

        /// <summary>Applied by v1.4.8's target search when it does not.</summary>
        public const float OtherMissionFactor = 0.8f;

        /// <summary>
        /// Target score for a mission the posture excludes (<see cref="ExcludesMission"/>).
        ///
        /// The v1.5.7 party AI keeps the best behavior scoring strictly above -1, so
        /// excluding a mission means returning something no caller can turn into a
        /// value above -1. The caller multiplies the score by non-negative factors (any
        /// of which may be 0); negative infinity stays negative infinity under a
        /// positive factor and becomes NaN under 0, and both compare false against -1.
        /// <c>float.MinValue</c> would not do: times 0 it is -0, which beats -1.
        /// </summary>
        public const float ExcludedMissionScore = float.NegativeInfinity;

        /// <summary>
        /// Whether a party with this posture must never take this mission: a Defensive
        /// party does not besiege or raid, an Aggressive one does not ride to a defence.
        /// </summary>
        public static bool ExcludesMission(Posture posture, PostureMission mission)
        {
            switch (posture)
            {
                case Posture.Defensive:
                    return mission == PostureMission.Besieger || mission == PostureMission.Raider;
                case Posture.Aggressive:
                    return mission == PostureMission.Defender;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Multiplier on a target's score during the target search (rules 2 and 3
        /// combined). Neutral parties are unaffected. Callers check
        /// <see cref="ExcludesMission"/> first; for an excluded pair this returns the
        /// mismatch factor v1.4.8 would have used had it not skipped the mission.
        /// </summary>
        public static float TargetScoreFactor(Posture posture, PostureMission mission)
        {
            if (posture == Posture.Neutral)
            {
                return 1f;
            }
            return Matches(posture, mission)
                ? MatchingMissionFactor * MatchingMissionFactor
                : OtherMissionFactor;
        }

        /// <summary>
        /// Multiplier on the value of the objective a party is already pursuing
        /// (rule 3 alone). v1.4.8's model computed that value through its own target
        /// score, so only the model's factor reached it - not the target search's.
        /// </summary>
        public static float ObjectiveValueFactor(Posture posture, PostureMission mission)
        {
            return Matches(posture, mission) ? MatchingMissionFactor : 1f;
        }

        private static bool Matches(Posture posture, PostureMission mission)
        {
            switch (posture)
            {
                case Posture.Defensive:
                    return mission == PostureMission.Defender;
                case Posture.Aggressive:
                    return mission == PostureMission.Besieger || mission == PostureMission.Raider;
                default:
                    return false;
            }
        }
    }
}
