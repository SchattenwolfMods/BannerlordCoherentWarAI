using CoherentWarAI.Logic;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using MCM.Common;

namespace CoherentWarAI.Settings
{
    /// <summary>
    /// In-game settings page (Options -> Mod Options). Every weight this mod applies
    /// is exposed here, because the shipped values are conservative starting points
    /// rather than tuned ones - and tuning them should not require a rebuild.
    ///
    /// This is the user-facing model; <see cref="CoherentWarAISettings"/> remains the
    /// plain object the AI logic reads, and <see cref="Apply"/> translates between
    /// them. Each feature has a master toggle so it can be isolated when judging
    /// what a campaign is actually doing.
    /// </summary>
    public sealed class CoherentWarAIMcmSettings : AttributeGlobalSettings<CoherentWarAIMcmSettings>
    {
        internal const string SavedId = "CoherentWarAI_v1";
        internal const string SavedFolder = "CoherentWarAI";

        public override string Id => SavedId;
        public override string DisplayName => "Coherent War AI";
        public override string FolderName => SavedFolder;
        public override string FormatType => "json2";

        private const string DefenceGroup = "1. Defence first";
        private const string TargetGroup = "2. Target selection";
        private const string CommitmentGroup = "3. Commitment";
        private const string CoordinationGroup = "4. Coordination";
        private const string MarshalGroup = "5. Marshal doctrine";
        private const string StrategyGroup = "6. Strategy";
        private const string GarrisonGroup = "7. Garrisons and gateways";
        private const string IntelligenceGroup = "8. What the AI knows";
        private const string DiagnosticsGroup = "9. Diagnostics";
        private const string CommandGroup = "10. Chain of command";
        private const string WarMessageGroup = "11. War messages";
        private const string WarSituationGroup = "12. War situation window";

        // --- 1. Defence first -------------------------------------------------

        // Migration (T-0632): MCM stores values under the property name. The old name was
        // EnableDefensivePosture; the new one makes saved files take the new default once.
        [SettingPropertyBool("Lords defend by default", Order = 0, RequireRestart = false,
            HintText = "Gives every lord a fixed daily role: most only defend, a limited number only attack. Off by default, because in long test campaigns realms defended more without it: lords released to attack never relieve a siege, and army leaders come from that group. The values below only matter while this is on.")]
        [SettingPropertyGroup(DefenceGroup, GroupOrder = 0)]
        public bool EnableFixedRoles { get; set; } = false;

        [SettingPropertyFloatingInteger("Share allowed to attack", 0.05f, 1f, "0%", Order = 1, RequireRestart = false,
            HintText = "Fraction of a realm's lords released for offence when nothing is threatened. Shrinks automatically as more of the realm comes under threat. Cannot be set to zero: that would freeze every AI offensive in the game permanently.")]
        [SettingPropertyGroup(DefenceGroup, GroupOrder = 0)]
        public float AggressiveShare { get; set; } = PosturePlanner.DefaultAggressiveShare;

        [SettingPropertyInteger("Defenders always held back", 0, 10, "0", Order = 2, RequireRestart = false,
            HintText = "Lords never released for offence. Capped so a small realm is never left unable to attack at all.")]
        [SettingPropertyGroup(DefenceGroup, GroupOrder = 0)]
        public int MinimumDefenders { get; set; } = PosturePlanner.DefaultMinimumDefenders;

        [SettingPropertyFloatingInteger("Weight of a lord's Valor", 0f, 0.45f, "0.00", Order = 3, RequireRestart = false,
            HintText = "How strongly the Valor trait decides who leads attacks. 0 means only strength counts. Capped below 0.5, above which the most cautious lords would score zero regardless of their troops and could no longer be ranked at all.")]
        [SettingPropertyGroup(DefenceGroup, GroupOrder = 0)]
        public float ValorWeight { get; set; } = PosturePlanner.DefaultValorWeight;

        [SettingPropertyBool("Manage your own clan parties", Order = 4, RequireRestart = false,
            HintText = "Give your companions' parties objectives too, so they stop wandering off and losing their troops. Your own party is never touched.")]
        [SettingPropertyGroup(DefenceGroup, GroupOrder = 0)]
        public bool ManagePlayerClanParties { get; set; } = true;

        // --- 2. Target selection ---------------------------------------------

        [SettingPropertyBool("De-greed target selection", Order = 0, RequireRestart = false,
            HintText = "Vanilla scoring is dominated by attacker-to-defender strength, so every lord converges on whichever fief is momentarily weakest.")]
        [SettingPropertyGroup(TargetGroup, GroupOrder = 1)]
        public bool EnableTargetDeGreed { get; set; } = true;

        [SettingPropertyFloatingInteger("Overkill onset", 1f, 4f, "0.0", Order = 1, RequireRestart = false,
            HintText = "Strength ratio beyond which extra superiority stops making a target more attractive.")]
        [SettingPropertyGroup(TargetGroup, GroupOrder = 1)]
        public float OverkillOnset { get; set; } = TargetWeights.DefaultOverkillOnset;

        [SettingPropertyFloatingInteger("Overkill damping", 0.1f, 1f, "0.00", Order = 2, RequireRestart = false,
            HintText = "How far a wildly over-matched target is pushed down. 1 disables the damping.")]
        [SettingPropertyGroup(TargetGroup, GroupOrder = 1)]
        public float OverkillMinFactor { get; set; } = TargetWeights.DefaultOverkillMinFactor;

        [SettingPropertyFloatingInteger("Front coherence floor", 0.1f, 1f, "0.00", Order = 3, RequireRestart = false,
            HintText = "Score multiplier for a target with no friendly ground near it. Lower means deep strikes are discouraged harder.")]
        [SettingPropertyGroup(TargetGroup, GroupOrder = 1)]
        public float FrontFloor { get; set; } = TargetWeights.DefaultFrontFloor;

        [SettingPropertyFloatingInteger("Front coherence gain", 0f, 2f, "0.00", Order = 4, RequireRestart = false,
            HintText = "Extra weight for targets on our own front.")]
        [SettingPropertyGroup(TargetGroup, GroupOrder = 1)]
        public float FrontGain { get; set; } = TargetWeights.DefaultFrontGain;

        [SettingPropertyFloatingInteger("Minimum score floor", 0.05f, 0.9f, "0.00", Order = 5, RequireRestart = false,
            HintText = "Least this mod may reduce a vanilla score to, however many weights stack. Attacks compete with defending and patrolling, so an over-damped attack would lose to standing around. Zero is unreachable because that guarantee is the point; 1 is unreachable because it would clamp away every damping weight and disable half the mod.")]
        [SettingPropertyGroup(TargetGroup, GroupOrder = 1)]
        public float MinimumWeightFloor { get; set; } = 0.25f;

        // --- 3. Commitment ----------------------------------------------------

        [SettingPropertyBool("Stop dithering at the gates", Order = 0, RequireRestart = false,
            HintText = "Vanilla re-decides every target each tick against one hard threshold, so a lord flips between attacking and aborting whenever defenders change - which is also exploitable by stepping in and out of a settlement.")]
        [SettingPropertyGroup(CommitmentGroup, GroupOrder = 2)]
        public bool EnableCommitmentHysteresis { get; set; } = true;

        [SettingPropertyFloatingInteger("Ratio to begin an attack", 1f, 4f, "0.0", Order = 1, RequireRestart = false,
            HintText = "Strength ratio required to commit to a new target.")]
        [SettingPropertyGroup(CommitmentGroup, GroupOrder = 2)]
        public float EngageRatio { get; set; } = EngagementHysteresis.DefaultEngageRatio;

        [SettingPropertyFloatingInteger("Ratio to abandon one", 0.5f, 3f, "0.0", Order = 2, RequireRestart = false,
            HintText = "Ratio below which a committed lord finally gives up. The gap to the value above is the hysteresis band.")]
        [SettingPropertyGroup(CommitmentGroup, GroupOrder = 2)]
        public float AbandonRatio { get; set; } = EngagementHysteresis.DefaultAbandonRatio;

        [SettingPropertyFloatingInteger("Protected commitment (hours)", 0f, 48f, "0", Order = 3, RequireRestart = false,
            HintText = "How long a fresh decision is left alone. An outright collapse of the lord's own force still ends it.")]
        [SettingPropertyGroup(CommitmentGroup, GroupOrder = 2)]
        public float MinCommitmentHours { get; set; } = EngagementHysteresis.DefaultMinCommitmentHours;

        // --- 4. Coordination --------------------------------------------------

        [SettingPropertyBool("Stop lords dogpiling one fief", Order = 0, RequireRestart = false,
            HintText = "Vanilla has no term anywhere for how much of our army is already heading somewhere, so whichever fief looks best to one lord looks best to all.")]
        [SettingPropertyGroup(CoordinationGroup, GroupOrder = 3)]
        public bool EnableCoordination { get; set; } = true;

        [SettingPropertyFloatingInteger("Force worth sending", 1f, 5f, "0.0", Order = 1, RequireRestart = false,
            HintText = "Strength considered sufficient for a target, as a multiple of its defenders. Arrivals beyond this are pushed elsewhere.")]
        [SettingPropertyGroup(CoordinationGroup, GroupOrder = 3)]
        public float RequiredMargin { get; set; } = ClaimPlanner.DefaultRequiredMargin;

        [SettingPropertyFloatingInteger("Crowding penalty", 0f, 1f, "0.00", Order = 2, RequireRestart = false,
            HintText = "Score multiplier for joining an effort that is already more than sufficient.")]
        [SettingPropertyGroup(CoordinationGroup, GroupOrder = 3)]
        public float SaturationSuppression { get; set; } = ClaimPlanner.DefaultSaturationSuppression;

        [SettingPropertyBool("Defenders hold the gateways", Order = 3, RequireRestart = false,
            HintText = "Post defending lords on the routes an invader must pass through, rather than wherever the last alarm came from. Suspended for anywhere already under attack.")]
        [SettingPropertyGroup(CoordinationGroup, GroupOrder = 3)]
        public bool EnableGatewayDefense { get; set; } = true;

        [SettingPropertyFloatingInteger("Pull toward gateways", 0f, 2f, "0.00", Order = 4, RequireRestart = false,
            HintText = "How strongly gateways attract defenders. Kept modest on purpose: watching a quiet gate must never outrank relieving a burning town.")]
        [SettingPropertyGroup(CoordinationGroup, GroupOrder = 3)]
        public float GatewayDefenseGain { get; set; } = ClaimPlanner.DefaultGatewayDefenseGain;

        // --- 5. Marshal doctrine ---------------------------------------------

        [SettingPropertyBool("Offensives are led", Order = 0, RequireRestart = false,
            HintText = "Only appointed marshals raise armies, so a realm sends a few real hosts instead of a scatter of small parties beaten one at a time. Your own clan and rulers are never restricted.")]
        [SettingPropertyGroup(MarshalGroup, GroupOrder = 4)]
        public bool EnableMarshalDoctrine { get; set; } = true;

        [SettingPropertyInteger("Lords per marshal", 1, 20, "0", Order = 1, RequireRestart = false,
            HintText = "How many offensive lords one marshal is expected to absorb. Higher means fewer, larger hosts.")]
        [SettingPropertyGroup(MarshalGroup, GroupOrder = 4)]
        public int SlotsPerMarshal { get; set; } = MarshalPlanner.DefaultSlotsPerMarshal;

        [SettingPropertyInteger("Simultaneous offensives", 1, 6, "0", Order = 2, RequireRestart = false,
            HintText = "Upper bound on marshals per realm. Several converging campaigns is the incoherence problem, not the fix.")]
        [SettingPropertyGroup(MarshalGroup, GroupOrder = 4)]
        public int MaxMarshals { get; set; } = MarshalPlanner.DefaultMaxMarshals;

        // --- 6. Strategy ------------------------------------------------------

        [SettingPropertyBool("Press one war at a time", Order = 0, RequireRestart = false,
            HintText = "A kingdom at war with three neighbours otherwise treats them alike and concludes none of them. Secondary wars are damped, never abandoned.")]
        [SettingPropertyGroup(StrategyGroup, GroupOrder = 5)]
        public bool EnableEnemyFocus { get; set; } = true;

        [SettingPropertyFloatingInteger("Priority war weight", 1f, 2f, "0.00", Order = 1, RequireRestart = false,
            HintText = "Preference for fiefs of the enemy chosen to be finished first.")]
        [SettingPropertyGroup(StrategyGroup, GroupOrder = 5)]
        public float PrimaryEnemyBoost { get; set; } = StrategicPriority.DefaultPrimaryEnemyBoost;

        [SettingPropertyFloatingInteger("Other wars weight", 0.1f, 1f, "0.00", Order = 2, RequireRestart = false,
            HintText = "How far other fronts are set aside. Too low and a second front stops being answered at all.")]
        [SettingPropertyGroup(StrategyGroup, GroupOrder = 5)]
        public float SecondaryEnemyDamp { get; set; } = StrategicPriority.DefaultSecondaryEnemyDamp;

        [SettingPropertyBool("Want conquests worth holding", Order = 3, RequireRestart = false,
            HintText = "Prefer fiefs that round off the border over ones jutting into enemy ground. OFF by default: measured in play it penalised 91% of all targets and rewarded none, because a conquest target is enemy ground by definition. Front coherence already judges nearness to our own land, and does it better.")]
        [SettingPropertyGroup(StrategyGroup, GroupOrder = 5)]
        public bool EnableHoldability { get; set; } = false;

        [SettingPropertyFloatingInteger("Salient penalty", 0f, 0.9f, "0.00", Order = 4, RequireRestart = false,
            HintText = "How far a conquest ringed by enemy holdings is discouraged. Only genuinely lopsided cases count - an ordinary border objective is left alone. A nudge, never a veto.")]
        [SettingPropertyGroup(StrategyGroup, GroupOrder = 5)]
        public float SalientPenalty { get; set; } = StrategicPriority.DefaultSalientPenalty;

        [SettingPropertyFloatingInteger("Consolidation bonus", 0f, 1f, "0.00", Order = 5, RequireRestart = false,
            HintText = "Extra weight for taking a fief whose neighbours are already ours, rounding off the border.")]
        [SettingPropertyGroup(StrategyGroup, GroupOrder = 5)]
        public float ConsolidationBonus { get; set; } = StrategicPriority.DefaultConsolidationBonus;

        // --- 7. Garrisons and gateways ---------------------------------------

        [SettingPropertyBool("Garrisons reflect the map", Order = 0, RequireRestart = false,
            HintText = "Vanilla sizes garrisons from economics alone, so the fief the enemy marches through is defended no better than one deep inside the realm.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public bool EnableGarrisonThreatAwareness { get; set; } = true;

        [SettingPropertyFloatingInteger("Interior garrison size", 0.3f, 1.5f, "0.00", Order = 1, RequireRestart = false,
            HintText = "Multiplier for quiet interior holdings. Below 1 frees those troops for the field army.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public float InteriorBase { get; set; } = GarrisonPlanner.DefaultInteriorBase;

        [SettingPropertyFloatingInteger("Border garrison size", 1f, 3f, "0.00", Order = 2, RequireRestart = false,
            HintText = "Multiplier for fiefs on a hostile border. Raise with care: garrisons cost wages and food.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public float BorderBase { get; set; } = GarrisonPlanner.DefaultBorderBase;

        [SettingPropertyInteger("Daily recruits when threatened", 1, 6, "0", Order = 3, RequireRestart = false,
            HintText = "Vanilla allows one a day plus building bonuses, which cannot refill a frontier garrison between raids. Never lowers a higher vanilla allowance.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public int RecruitCapMax { get; set; } = GarrisonPlanner.DefaultRecruitCapMax;

        [SettingPropertyBool("Find gateways by route", Order = 4, RequireRestart = false,
            HintText = "Walk the campaign map's travel graph to find the settlements an invader must pass through, instead of merely counting foreign neighbours. Alternative routes dissolve a gate's importance.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public bool EnableChokepointAnalysis { get; set; } = true;

        [SettingPropertyFloatingInteger("Gateway garrison bonus", 0f, 2f, "0.00", Order = 5, RequireRestart = false,
            HintText = "Extra garrison for the gates of a realm, on top of the border multiplier.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public float ChokepointGain { get; set; } = GarrisonPlanner.DefaultChokepointGain;

        [SettingPropertyBool("Border drill", Order = 6, RequireRestart = false,
            HintText = "Garrisons of fortresses facing a kingdom at war with them train harder (extra daily troop XP, more at gateways). The owner pays for it through a higher garrison wage, and only while the clan has gold.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public bool EnableBorderDrill { get; set; } = true;

        // Renamed from BorderDrillXp / BorderDrillWageSharePerXp: MCM stores values under the property
        // name, so the old saved 3 XP and 0.10 per XP must not combine with the new scale (10 XP at
        // 0.10 would double the wage). The new names start from the new defaults.
        [SettingPropertyInteger("Border drill max XP", 0, 20, "0", Order = 7, RequireRestart = false,
            HintText = "Maximum daily troop XP per man at the busiest border (a perfect gateway under full threat). A quiet plain border gets a fifth of it, a gateway or a threat adds up to two fifths each. For comparison, the vanilla castle training ground gives +3 to +5 per man and day.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public int BorderDrillMaxXp { get; set; } = GarrisonDrillPlanner.DefaultMaxXp;

        [SettingPropertyFloatingInteger("Border drill wage per XP", 0f, 0.5f, "0.00", Order = 8, RequireRestart = false,
            HintText = "Share of the garrison wage added for each point of drill XP. At 0.03 and 10 XP the garrison costs 30 % more.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public float BorderDrillWagePerXp { get; set; } = GarrisonDrillPlanner.DefaultWagePerXp;

        [SettingPropertyBool("Defense panel", Order = 9, RequireRestart = false,
            HintText = "Adds a \"Defense\" entry to the keep and castle menus of your own fiefs: threat, garrison against known enemies, target size, one recommendation, patrol and drill status.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public bool EnableDefensePanel { get; set; } = true;

        [SettingPropertyBool("Patrols on by default (your fiefs)", Order = 10, RequireRestart = false,
            HintText = "Whether your own fortresses send out guard patrols unless you chose otherwise for that fief in the defense panel. Off by default: patrols cost garrison strength and are opt-in.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 6)]
        public bool PlayerFiefPatrolDefault { get; set; } = false;

        [SettingPropertyBool("Guard patrols", Order = 11, RequireRestart = false,
            HintText = "Threatened border fortresses send part of their garrison out as a patrol against clearly weaker enemies nearby, and take the men back afterwards. Turning this off recalls every patrol on the next tick. Before removing the mod, switch this off and wait one in-game day. Player fiefs follow the per-fief switch in the defense panel (default off, set in MCM).")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 8)]
        public bool EnableGuardPatrols { get; set; } = true;

        [SettingPropertyFloatingInteger("Patrol: lowest threat", 0f, 1f, "0.00", Order = 12, RequireRestart = false,
            HintText = "A patrol only leaves when the threat to the fortress (enemy strength relative to its defenders) is at least this high.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 8)]
        public float PatrolBandLow { get; set; } = GuardPatrolPlanner.DefaultBandLow;

        [SettingPropertyFloatingInteger("Patrol: highest threat", 0f, 1f, "0.00", Order = 13, RequireRestart = false,
            HintText = "No patrol leaves when the threat is above this. At parity (1.00) or above the garrison always stays inside.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 8)]
        public float PatrolBandHigh { get; set; } = GuardPatrolPlanner.DefaultBandHigh;

        [SettingPropertyFloatingInteger("Patrol: max garrison share", 0.05f, 0.6f, "0%", Order = 14, RequireRestart = false,
            HintText = "Largest share of the garrison a patrol may take. It never takes the garrison below the vanilla minimum or 60 % of the target size.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 8)]
        public float PatrolMaxGarrisonShare { get; set; } = GuardPatrolPlanner.DefaultMaxGarrisonShare;

        [SettingPropertyInteger("Patrol: minimum size", 5, 100, "0", Order = 15, RequireRestart = false,
            HintText = "No patrol is formed below this many men.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 8)]
        public int PatrolMinDetachment { get; set; } = GuardPatrolPlanner.DefaultMinDetachment;

        [SettingPropertyFloatingInteger("Patrol: max hours out", 6f, 72f, "0", Order = 16, RequireRestart = false,
            HintText = "A patrol returns to its garrison after at most this many game hours.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 8)]
        public float PatrolMaxHours { get; set; } = GuardPatrolPlanner.DefaultMaxHours;

        [SettingPropertyInteger("Patrol: map-wide cap", 1, 100, "0", Order = 17, RequireRestart = false,
            HintText = "Most patrols out at the same time on the whole map.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 8)]
        public int PatrolMapCap { get; set; } = GuardPatrolPlanner.DefaultMapCap;

        [SettingPropertyButton("Recall all guard patrols", Content = "Recall", Order = 18, RequireRestart = false,
            HintText = "Sends every patrol home now; the men rejoin their garrison when they arrive. Only works inside a running campaign.")]
        [SettingPropertyGroup(GarrisonGroup, GroupOrder = 8)]
        public System.Action RecallGuardPatrols { get; set; } = Behaviors.GuardPatrolBehavior.RecallAll;

        [SettingPropertyBool("Idle defenders hunt bandits", Order = 6, RequireRestart = false,
            HintText = "Vanilla lords never seek bandits out at all - they only fight them by walking into them. Lords held back for defence with nothing to do will now clear nearby bands, which protects villages and is how troops gain experience.")]
        [SettingPropertyGroup(CoordinationGroup, GroupOrder = 3)]
        public bool EnableBanditHunting { get; set; } = true;

        [SettingPropertyFloatingInteger("Superiority needed to spare lords", 1f, 3f, "0.00", Order = 7, RequireRestart = false,
            HintText = "How much stronger than its main enemy a realm must be before it sends anyone after bandits. At 1.0 even an evenly matched war allows it; higher values keep every lord at the front.")]
        [SettingPropertyGroup(CoordinationGroup, GroupOrder = 3)]
        public float BanditRequiredSuperiority { get; set; } = BanditHuntPlanner.DefaultRequiredSuperiority;

        [SettingPropertyFloatingInteger("Advantage needed over a band", 1f, 4f, "0.00", Order = 8, RequireRestart = false,
            HintText = "Strength a hunter needs over its quarry. A lord lost to bandits is worse than bandits left alone.")]
        [SettingPropertyGroup(CoordinationGroup, GroupOrder = 3)]
        public float BanditRequiredAdvantage { get; set; } = BanditHuntPlanner.DefaultRequiredHunterAdvantage;

        // --- 8. What the AI knows ---------------------------------------------

        [SettingPropertyBool("Word travels between lords", Order = 0, RequireRestart = false,
            HintText = "Sightings of an enemy force are relayed to the lords of the same realm at a rider's pace, and fade as they age. Everything else in this section is built on those reports, so switching this off switches all of it off.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public bool EnableSightingNetwork { get; set; } = true;

        [SettingPropertyFloatingInteger("How fast word spreads", 0.5f, 20f, "0.0", Order = 1, RequireRestart = false,
            HintText = "Map distance a report covers per hour. Lower means outlying lords learn of an invasion late, which is the point of having a network at all.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public float SightingRelaySpeed { get; set; } = SightingNetwork.DefaultRelaySpeed;

        [SettingPropertyFloatingInteger("How long a report is trusted (hours)", 6f, 168f, "0", Order = 2, RequireRestart = false,
            HintText = "A sighting decays to nothing over this span. Long enough to react, short enough that a week-old rumour does not move armies.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public float SightingLifetimeHours { get; set; } = SightingNetwork.DefaultSightingLifetimeHours;

        [SettingPropertyBool("Scouts differ in quality", Order = 3, RequireRestart = false,
            HintText = "A party's Scouting skill decides how far it sees and how much its reports are worth. Off means every party observes equally well, which is what vanilla effectively does.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public bool EnableScoutSkill { get; set; } = true;

        [SettingPropertyBool("Strike where the enemy cannot answer", Order = 4, RequireRestart = false,
            HintText = "A realm whose host is committed to a siege elsewhere cannot also hold its border, and its fiefs become worth attacking. Acts only on what our own scouts reported - reading the enemy's true commitment would hand back the omniscience this section exists to remove.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public bool EnableDistractionExploit { get; set; } = true;

        [SettingPropertyBool("Attack only what is known", Order = 5, RequireRestart = false,
            HintText = "A fief nobody has laid eyes on is a worse objective than one we watch. Settlements bordering our own land are always considered known. Needs 'Word travels between lords' - there is nothing to know without scouts.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public bool EnableKnowledgeWeight { get; set; } = true;

        [SettingPropertyFloatingInteger("Penalty for the unknown", 0f, 0.9f, "0.00", Order = 6, RequireRestart = false,
            HintText = "How far an unseen fief is discouraged. At 0 the weight does nothing; kept below 1 so a target never falls out of consideration entirely and the AI can still push into unfamiliar ground.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public float UnknownTargetPenalty { get; set; } = SightingNetwork.DefaultUnknownPenalty;

        [SettingPropertyFloatingInteger("How long a look counts (hours)", 24f, 720f, "0", Order = 7, RequireRestart = false,
            HintText = "How long having seen a settlement keeps counting as knowing it. Longer than a force sighting, because terrain and walls do not move.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public float KnowledgeLifetimeHours { get; set; } = 240f;

        [SettingPropertyBool("Show unscouted enemy settlements on the map", Order = 8, RequireRestart = false,
            HintText = "Draws a question-mark icon over enemy settlements our kingdom has not recently scouted - the same fog-of-war state 'Attack only what is known' already uses to judge targets, made visible. Only shown for fiefs we are at war with; nothing is drawn at peace.")]
        [SettingPropertyGroup(IntelligenceGroup, GroupOrder = 7)]
        public bool ShowUnknownSettlementMarkers { get; set; } = true;

        // --- 9. Diagnostics ---------------------------------------------------

        [SettingPropertyBool("Write a decision log", Order = 0, RequireRestart = true,
            HintText = "Writes the decision log to Documents/Mount and Blade II Bannerlord/CoherentWarAI. On by default; switch it off for no file at all. What it holds depends on \"Detailed decision log\".")]
        [SettingPropertyGroup(DiagnosticsGroup, GroupOrder = 8)]
        public bool EnableLogging { get; set; } = true;

        // MCM stores values under the property name, so a saved settings file that already holds
        // this key keeps its saved value; only a file without the key, or a reset to defaults,
        // gets the new default.
        [SettingPropertyBool("Detailed decision log", Order = 1, RequireRestart = false,
            HintText = "On by default until the public release. Writes every new or changed decision as its own line (who, what, why, result), a daily summary per feature and every click in the mod's windows, so that a play session can be checked feature by feature. Repeating decisions are only counted. Capped at 10 MB per file, at most two files per session. Off writes the compact log with weekly summaries.")]
        [SettingPropertyGroup(DiagnosticsGroup, GroupOrder = 8)]
        public bool DetailedDecisionLog { get; set; } = true;

        [SettingPropertyBool("Log every target score", Order = 2, RequireRestart = true,
            HintText = "Very noisy - target scoring runs hundreds of times per game hour. Only worth enabling to dissect one specific situation.")]
        [SettingPropertyGroup(DiagnosticsGroup, GroupOrder = 8)]
        public bool VerboseScoreLogging { get; set; } = false;

        [SettingPropertyBool("Prevent the War Sails pirate crash", Order = 3, RequireRestart = false,
            HintText = "War Sails ends the game when a lord at sea goes after pirates in a spot for which the game knows no closest port. With this on, the lord leaves those pirates alone instead, and the log gets one line per day with the number of crashes prevented. Does nothing without War Sails.")]
        [SettingPropertyGroup(DiagnosticsGroup, GroupOrder = 8)]
        public bool EnableNavalCrashGuard { get; set; } = true;

        // --- 10. Chain of command ----------------------------------------------

        [SettingPropertyBool("Durable chain of command", Order = 0, RequireRestart = false,
            HintText = "Today's marshal is re-decided from scratch every day and only ever vetoes army-raising. With this on, a realm appoints durable, term-based holders for Defence, Offence and (where it has a fleet) Naval, scored by Leadership and Tactics as well as strength. Off reproduces today's one-day marshal exactly and writes no Command log lines.")]
        [SettingPropertyGroup(CommandGroup, GroupOrder = 9)]
        public bool EnableChainOfCommand { get; set; } = true;

        [SettingPropertyBool("Generate naval orders", Order = 1, RequireRestart = false,
            HintText = "Lets a realm's Naval domain holder issue patrol directives to naval-capable lords. Off leaves ships to vanilla's own navigation with no coordination between them, even with chain of command otherwise on.")]
        [SettingPropertyGroup(CommandGroup, GroupOrder = 9)]
        public bool EnableNavalOrders { get; set; } = true;

        [SettingPropertyFloatingInteger("Weight of command skill", 0f, 2f, "0.00", Order = 2, RequireRestart = false,
            HintText = "How much Leadership and Tactics decide who becomes a domain holder, on top of strength and rank, and how long that holder's orders stay valid - 24 to 96 hours instead of a flat 48. 0 is a no-op: selection and order lifetime are both byte-identical to a build that never read either skill.")]
        [SettingPropertyGroup(CommandGroup, GroupOrder = 9)]
        public float MarshalCommandWeight { get; set; } = MarshalPlanner.DefaultCommandWeight;

        [SettingPropertyInteger("Term length (days)", 1, 30, "0", Order = 3, RequireRestart = false,
            HintText = "How long a domain holder keeps the post before the realm reconsiders. Shorter reacts faster to a challenger; longer means fewer disruptive hand-overs.")]
        [SettingPropertyGroup(CommandGroup, GroupOrder = 9)]
        public int MarshalTermDays { get; set; } = 7;

        [SettingPropertyInteger("Naval patrols per realm", 1, 6, "0", Order = 4, RequireRestart = false,
            HintText = "Upper bound on simultaneous patrol lanes a realm's admiral runs at once, however many ports or ships it has.")]
        [SettingPropertyGroup(CommandGroup, GroupOrder = 9)]
        public int MaxNavalPatrolsPerRealm { get; set; } = 2;

        // --- 11. War messages -------------------------------------------------

        [SettingPropertyBool("War messages", Order = 0, RequireRestart = false,
            HintText = "Short on-screen notices about your own realm's war: a newly sighted enemy army near your territory and a siege of a realm fief. Only while you belong to a kingdom; each cause is reported at most once per 24 game hours.")]
        [SettingPropertyGroup(WarMessageGroup, GroupOrder = 10)]
        public bool EnableWarMessages { get; set; } = true;

        [SettingPropertyBool("Enemy army sighted", Order = 1, RequireRestart = false,
            HintText = "Notice when your realm's lords sight an enemy army in or at the border of your territory. Needs \"Word travels between lords\".")]
        [SettingPropertyGroup(WarMessageGroup, GroupOrder = 10)]
        public bool WarMessageSighting { get; set; } = true;

        [SettingPropertyBool("Fief under siege", Order = 2, RequireRestart = false,
            HintText = "Notice when a fief of your realm is besieged. Sieges of your own clan's fiefs are already announced by the base game and are skipped here.")]
        [SettingPropertyGroup(WarMessageGroup, GroupOrder = 10)]
        public bool WarMessageSiege { get; set; } = true;

        [SettingPropertyFloatingInteger("Minimum army strength", 0f, 3000f, "0", Order = 3, RequireRestart = false,
            HintText = "Sighted armies weaker than this are not reported. Does not apply to sieges.")]
        [SettingPropertyGroup(WarMessageGroup, GroupOrder = 10)]
        public float WarMessageMinStrength { get; set; } = 300f;

        // --- 12. War situation window ------------------------------------------

        [SettingPropertyBool("War situation window", Order = 0, RequireRestart = false,
            HintText = "A read-only window on the campaign map with the war situation of your own realm: stance, marshals, primary enemy, threatened fiefs, recent sightings and naval patrols. It only shows what your realm knows. Only while you belong to a kingdom.")]
        [SettingPropertyGroup(WarSituationGroup, GroupOrder = 11)]
        public bool EnableWarSituationWindow { get; set; } = true;

        [SettingPropertyDropdown("Window key", Order = 1, RequireRestart = false,
            HintText = "Opens and closes the war situation window on the campaign map. The default H is not bound by the base game on the map; pick Unbound to open it by no key. Other mods may use the same key.")]
        [SettingPropertyGroup(WarSituationGroup, GroupOrder = 11)]
        public Dropdown<string> WarSituationKey { get; set; } = new Dropdown<string>(WarSituationKeys.Choices, 1);

        /// <summary>
        /// Copies the page into the plain settings object the AI logic reads.
        /// Values not exposed here keep their defaults - they are derived or too
        /// fine-grained to be worth a slider.
        /// </summary>
        public void Apply(CoherentWarAISettings target)
        {
            if (target == null)
            {
                return;
            }

            target.EnableFixedRoles = EnableFixedRoles;
            target.AggressiveShare = AggressiveShare;
            target.MinimumDefenders = MinimumDefenders;
            target.ValorWeight = ValorWeight;
            target.ManagePlayerClanParties = ManagePlayerClanParties;

            target.EnableTargetDeGreed = EnableTargetDeGreed;
            target.OverkillOnset = OverkillOnset;
            target.OverkillMinFactor = OverkillMinFactor;
            target.FrontFloor = FrontFloor;
            target.FrontGain = FrontGain;
            target.MinimumWeightFloor = MinimumWeightFloor;

            target.EnableCommitmentHysteresis = EnableCommitmentHysteresis;
            target.EngageRatio = EngageRatio;
            target.AbandonRatio = AbandonRatio;
            target.MinCommitmentHours = MinCommitmentHours;

            target.EnableCoordination = EnableCoordination;
            target.RequiredMargin = RequiredMargin;
            target.SaturationSuppression = SaturationSuppression;
            target.EnableGatewayDefense = EnableGatewayDefense;
            target.GatewayDefenseGain = GatewayDefenseGain;

            target.EnableBanditHunting = EnableBanditHunting;
            target.BanditRequiredSuperiority = BanditRequiredSuperiority;
            target.BanditRequiredAdvantage = BanditRequiredAdvantage;

            target.EnableMarshalDoctrine = EnableMarshalDoctrine;
            target.SlotsPerMarshal = SlotsPerMarshal;
            target.MaxMarshals = MaxMarshals;

            target.EnableEnemyFocus = EnableEnemyFocus;
            target.PrimaryEnemyBoost = PrimaryEnemyBoost;
            target.SecondaryEnemyDamp = SecondaryEnemyDamp;
            target.EnableHoldability = EnableHoldability;
            target.SalientPenalty = SalientPenalty;
            target.ConsolidationBonus = ConsolidationBonus;

            target.EnableGarrisonThreatAwareness = EnableGarrisonThreatAwareness;
            target.EnableBorderDrill = EnableBorderDrill;
            target.BorderDrillMaxXp = BorderDrillMaxXp;
            target.BorderDrillWagePerXp = BorderDrillWagePerXp;
            target.EnableDefensePanel = EnableDefensePanel;
            target.PlayerFiefPatrolDefault = PlayerFiefPatrolDefault;
            target.EnableGuardPatrols = EnableGuardPatrols;
            target.PatrolBandLow = PatrolBandLow;
            target.PatrolBandHigh = PatrolBandHigh;
            target.PatrolMaxGarrisonShare = PatrolMaxGarrisonShare;
            target.PatrolMinDetachment = PatrolMinDetachment;
            target.PatrolMaxHours = PatrolMaxHours;
            target.PatrolMapCap = PatrolMapCap;
            target.InteriorBase = InteriorBase;
            target.BorderBase = BorderBase;
            target.RecruitCapMax = RecruitCapMax;
            target.EnableChokepointAnalysis = EnableChokepointAnalysis;
            target.ChokepointGain = ChokepointGain;

            target.EnableSightingNetwork = EnableSightingNetwork;
            target.SightingRelaySpeed = SightingRelaySpeed;
            target.SightingLifetimeHours = SightingLifetimeHours;
            target.EnableScoutSkill = EnableScoutSkill;
            target.EnableDistractionExploit = EnableDistractionExploit;
            target.EnableKnowledgeWeight = EnableKnowledgeWeight;
            target.UnknownTargetPenalty = UnknownTargetPenalty;
            target.KnowledgeLifetimeHours = KnowledgeLifetimeHours;
            target.ShowUnknownSettlementMarkers = ShowUnknownSettlementMarkers;

            target.EnableLogging = EnableLogging;
            target.DetailedDecisionLog = DetailedDecisionLog;
            target.VerboseScoreLogging = VerboseScoreLogging;

            target.EnableChainOfCommand = EnableChainOfCommand;
            target.EnableNavalOrders = EnableNavalOrders;
            target.EnableNavalCrashGuard = EnableNavalCrashGuard;
            target.MarshalCommandWeight = MarshalCommandWeight;
            target.MarshalTermDays = MarshalTermDays;
            target.MaxNavalPatrolsPerRealm = MaxNavalPatrolsPerRealm;

            target.EnableWarMessages = EnableWarMessages;
            target.WarMessageSighting = WarMessageSighting;
            target.WarMessageSiege = WarMessageSiege;
            target.WarMessageMinStrength = WarMessageMinStrength;

            target.EnableWarSituationWindow = EnableWarSituationWindow;
            target.WarSituationKey = WarSituationKey.SelectedValue ?? WarSituationKeys.None;
        }
    }
}

