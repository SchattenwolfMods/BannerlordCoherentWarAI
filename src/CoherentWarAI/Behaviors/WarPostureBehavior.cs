using System;
using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Slice B-def - defense-first posture.
    ///
    /// Vanilla gives AI lords no standing posture, so nobody holds their own
    /// territory; defense only reacts once a settlement is already under attack.
    /// This behavior assigns postures explicitly: most lords default to defending,
    /// and only a limited, threat-scaled number are released to attack.
    ///
    /// Up to game v1.4.8 the posture was written into the engine's party objective,
    /// which vanilla scoring honored. v1.5.7 removed that objective, so the posture
    /// now lives in this behavior's own registry (<see cref="GetPosture"/>) and
    /// <see cref="CoherentWarAI.Models.CoherentTargetScoreModel"/> applies it to
    /// target scoring - still without a Harmony patch.
    ///
    /// Runs once a day per kingdom. Nothing is persisted - the posture is recomputed
    /// from live state, so the mod stays save-compatible and safe to add or remove.
    /// </summary>
    public class WarPostureBehavior : CampaignBehaviorBase
    {
        private readonly List<MobileParty> _candidates = new List<MobileParty>();
        private readonly List<float> _scores = new List<float>();

        private static HashSet<MobileParty> _marshals = new HashSet<MobileParty>();

        // Today's posture per party, rebuilt by each daily pass and swapped in once
        // complete; a party skipped today because it follows someone else's army
        // keeps yesterday's (PostureCarryOver). Transient by design: a party missing
        // here is Neutral.
        private static Dictionary<MobileParty, Posture> _postures = new Dictionary<MobileParty, Posture>();

        // Host-first predicates for PosturePlanner.RankForOffense, cached so the
        // daily ranking allocates no delegate per realm.
        private static readonly Func<MobileParty, bool> OffensiveHostsFirst =
            party => PosturePlanner.TakesSlotFirst(LeadsHost(party), party.Army?.ArmyType == Army.ArmyTypes.Defender);
        private static readonly Func<MobileParty, bool> PlainRanking = party => false;

        /// <summary>
        /// Whether this lord currently leads one of his realm's offensives. Only
        /// marshals raise armies; the rest fall in behind one or hold their ground.
        ///
        /// Delegates to <see cref="CommandBehavior.IsMarshal(Hero)"/> when chain of
        /// command is on, so a Naval domain holder counts too; falls back to today's
        /// same-day HashSet when the feature is off (AC10).
        /// </summary>
        public static bool IsMarshal(MobileParty party)
        {
            if (party == null)
            {
                return false;
            }
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings != null && settings.EnableChainOfCommand)
            {
                return CommandBehavior.IsMarshal(party.LeaderHero);
            }
            return _marshals.Contains(party);
        }

        /// <summary>
        /// The posture the latest pass gave this party (or carried over for it, see
        /// <see cref="KeepsPosture"/>), or <see cref="Posture.Neutral"/> when it has
        /// none. Reads Neutral whenever the posture feature is off, so switching it
        /// off mid-day takes effect at once; switching it on (or changing what the
        /// pass depends on) only takes effect at the next daily pass.
        /// </summary>
        public static Posture GetPosture(MobileParty party)
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (party == null || settings == null || !settings.EnableDefensivePosture)
            {
                return Posture.Neutral;
            }
            return _postures.TryGetValue(party, out Posture posture) ? posture : Posture.Neutral;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
            // Without this, marshals stay unappointed until the first daily tick
            // after a load - and an unappointed realm cannot raise armies at all.
            // The same pass replaces the posture registry, so nothing from a
            // previously loaded campaign survives into this one.
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            // Nothing from an earlier campaign in this process may be carried over
            // into this one: its parties can still read as active.
            ResetCampaignState();
            OnDailyTick();
        }

        /// <summary>
        /// Drops the static per-campaign state, so a finished campaign's parties are
        /// not kept alive after returning to the main menu. Called by
        /// <see cref="SubModule.OnGameEnd"/> and before the first pass of a session.
        /// </summary>
        internal static void ResetCampaignState()
        {
            _marshals = new HashSet<MobileParty>();
            _postures = new Dictionary<MobileParty, Posture>();
            ThreatenedCache.Clear();
        }

        /// <summary>Posture is derived from live state; nothing to save.</summary>
        public override void SyncData(IDataStore dataStore)
        {
        }

        private void OnDailyTick()
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;

            // Diagnostics are their own feature with their own switch: the counters
            // are fed by target scoring, which runs regardless of what happens
            // below, so they must be reported and reset even when nothing here does.
            // The detailed log writes the day's feature lines under their own heading.
            WarAiLog.BeginDaySummary();
            WarAiStats.FlushDaily();
            NavalInitiativeGuardModel.FlushDaily();
            WarAiLog.EndDaySummary();
            WarAiLog.Flush();

            // The Offense holders this pass publishes replace yesterday's wholesale,
            // whatever happens below: a realm skipped today, or a pass that does not
            // run (posture and doctrine off, chain of command on), must not keep
            // appointments from an earlier posture (T-0118). Cleared and republished
            // within this one call, so no reader sees the empty set in between.
            CommandBehavior.ClearOffenseHolders();

            // Marshal bookkeeping must not depend on the posture toggle: the army
            // model vetoes non-marshals, so an unappointed realm could never raise
            // an army again. Either feature keeps this running.
            if (settings == null || (!settings.EnableDefensivePosture && !settings.EnableMarshalDoctrine))
            {
                // Clear on the way out, or yesterday's appointments linger forever
                // and keep those lords excluded from other duties.
                if (_marshals.Count > 0)
                {
                    _marshals = new HashSet<MobileParty>();
                }
                if (_postures.Count > 0)
                {
                    _postures = new Dictionary<MobileParty, Posture>();
                }
                return;
            }

            WarAiLog.SectionDetail(WarAiLog.GameDate() + " - war posture");
            _marshals = new HashSet<MobileParty>();
            // Built aside and published after every realm is done, so readers keep
            // yesterday's postures until today's are complete. Stays empty with the
            // posture feature off (doctrine only), which leaves every lord Neutral.
            Dictionary<MobileParty, Posture> postures = new Dictionary<MobileParty, Posture>();

            foreach (Kingdom kingdom in Kingdom.All)
            {
                if (kingdom == null || kingdom.IsEliminated)
                {
                    continue;
                }
                AssignPostures(kingdom, settings, postures);
            }

            if (settings.EnableDefensivePosture)
            {
                PostureCarryOver.CarryInto(postures, _postures, party => KeepsPosture(party, settings));
            }
            _postures = postures;

            WarAiLog.Flush();
        }

        private void AssignPostures(Kingdom kingdom, CoherentWarAISettings settings, Dictionary<MobileParty, Posture> postures)
        {
            CollectCandidates(kingdom, settings);
            if (_candidates.Count == 0)
            {
                // No lord to post: the realm has no Offense holders today. Yesterday's
                // are not carried over - OnDailyTick cleared them before this pass.
                return;
            }

            List<ThreatenedFief<Settlement>> threatened = new List<ThreatenedFief<Settlement>>();
            float threatRatio = CalculateThreatRatio(kingdom, threatened);
            StoreThreatenedFiefs(kingdom, threatened);
            int aggressiveSlots = PosturePlanner.AggressiveSlotCount(
                _candidates.Count, threatRatio, settings.AggressiveShare, settings.MinimumDefenders);

            // The detailed log writes this realm's daily line once the marshals are known
            // (LogRealmDay); the compact log averages it per realm and reports it weekly.
            if (WarAiLog.Summarizing)
            {
                // The compact log averages this per realm and reports it weekly.
                WarAiLog.Digest.AddPosture(kingdom.Name.ToString(), _candidates.Count, kingdom.FactionsAtWarWith.Count,
                    threatRatio, aggressiveSlots, _candidates.Count - aggressiveSlots);
            }

            List<MobileParty> attackers = new List<MobileParty>();

            // Rank by aggression score (descending) so the strongest, boldest lords
            // take the offensive slots. Under the doctrine a lord already leading a
            // non-defender host ranks first (T-0115): the mod never disbands a host,
            // so outside the slots it would be an offensive no marshal post counts.
            // The slot count is not raised for him - on a "0 may attack" day his host
            // stays Defensive. A defender (relief) host gets no priority, so it is not
            // pushed into Aggressive and keeps its mission. Without the doctrine
            // vanilla raises hosts freely, so the plain ranking stays.
            PosturePlanner.RankForOffense(_candidates, _scores,
                settings.EnableMarshalDoctrine ? OffensiveHostsFirst : PlainRanking);

            for (int rank = 0; rank < _candidates.Count; rank++)
            {
                Posture posture = PosturePlanner.DecidePosture(rank, aggressiveSlots);
                MobileParty party = _candidates[rank];
                if (settings.EnableDefensivePosture)
                {
                    postures[party] = posture;
                    // Feeds the contention counter (AC13 / SPEC SS11.4): a party
                    // written by more than one subsystem the same day is a bug.
                    WarAiStats.RecordPartyWrite(party, "Posture", WarAiStats.WriteChannel.Objective);
                }

                // Only the lords released to attack are named individually - listing
                // every defender each day would drown the interesting lines.
                if (posture == Posture.Aggressive)
                {
                    attackers.Add(party);
                }
            }

            int marshalCount = AppointMarshals(kingdom, attackers, settings);
            if (WarAiLog.Diagnostics)
            {
                LogRealmDay(kingdom, attackers, marshalCount, threatRatio, aggressiveSlots);
            }
        }

        /// <summary>
        /// The detailed log's posture lines for one realm: always the one daily line (parties,
        /// wars, threat, how many may attack, who the marshals are), and a line per lord only
        /// when his role changed - became marshal, released to attack, back to defence. The
        /// first sight of a lord on defence is the default and says nothing. A lord keeps the
        /// role of his last line until the next one.
        /// </summary>
        private void LogRealmDay(Kingdom kingdom, List<MobileParty> attackers, int marshalCount, float threatRatio, int aggressiveSlots)
        {
            List<string> marshalNames = new List<string>(marshalCount);
            HashSet<MobileParty> attackerSet = new HashSet<MobileParty>();
            for (int i = 0; i < attackers.Count; i++)
            {
                attackerSet.Add(attackers[i]);
                if (i < marshalCount)
                {
                    marshalNames.Add(WarAiLog.HeroRef(attackers[i].LeaderHero));
                }
            }

            // "of realm threatened" is the mean fief threat since T-0143. The wording
            // stays: tools/Check-CommandLog.ps1 and Compare-Ac25a.ps1 parse this line,
            // including the marshals at its end.
            WarAiLog.Write("Posture", string.Format(
                "{0}: {1} parties, {2} war(s), {3:P0} of realm threatened -> {4} may attack, {5} defend; marshals: {6}",
                kingdom.Name, _candidates.Count, kingdom.FactionsAtWarWith.Count,
                threatRatio, aggressiveSlots, _candidates.Count - aggressiveSlots,
                marshalNames.Count == 0 ? "none" : string.Join(", ", marshalNames.ToArray())));
            WarAiLog.Count(DayFeatures.Posture, DayFeatures.Realms);
            WarAiLog.Count(DayFeatures.Posture, DayFeatures.MayAttack, aggressiveSlots);
            WarAiLog.Count(DayFeatures.Posture, DayFeatures.Defend, _candidates.Count - aggressiveSlots);
            WarAiLog.Count(DayFeatures.Marshal, DayFeatures.Marshals, marshalCount);

            HashSet<MobileParty> marshalSet = new HashSet<MobileParty>();
            for (int i = 0; i < marshalCount; i++)
            {
                marshalSet.Add(attackers[i]);
            }

            foreach (MobileParty party in _candidates)
            {
                Hero lord = party.LeaderHero;
                bool isMarshal = marshalSet.Contains(party);
                bool attacks = attackerSet.Contains(party);
                string role = isMarshal ? "MARSHAL" : attacks ? "attacks" : "defends";

                bool news = WarAiLog.IsNewDecision(DayFeatures.Posture, lord.StringId, role, null, out DecisionObservation seen);
                if (attacks)
                {
                    // Whether the doctrine's choice of who leads moved: a new post or a lost one.
                    WarAiLog.Decided(DayFeatures.Marshal, news && (isMarshal || seen.Previous == "MARSHAL"));
                }
                if (!news || (seen.Verdict == DecisionVerdict.New && !attacks))
                {
                    continue;
                }

                WarAiLog.Write("Posture", string.Format(
                    "  {0}: {1} (strength {2:F0}, valor {3}{4}){5}",
                    role,
                    WarAiLog.HeroRef(lord),
                    party.Party.EstimatedStrength,
                    lord.GetTraitLevel(DefaultTraits.Valor),
                    lord.Clan == Clan.PlayerClan ? ", your clan" : string.Empty,
                    seen.Verdict == DecisionVerdict.Changed ? " - was " + seen.Previous : string.Empty));
            }
        }

        /// <summary>
        /// Picks who leads the realm's offensives. Only these lords raise armies;
        /// the others released for offence are the men they call on, which turns a
        /// scatter of small parties into a few real hosts.
        /// </summary>
        private int AppointMarshals(Kingdom kingdom, List<MobileParty> attackers, CoherentWarAISettings settings)
        {
            int marshalCount = settings.EnableMarshalDoctrine
                ? MarshalPlanner.MarshalCount(attackers.Count, settings.SlotsPerMarshal, settings.MaxMarshals)
                : 0;

            // Rank by fitness for the post - strength first, nudged by boldness and
            // by rank, so a ruler tends to lead his own host - with lords already
            // leading a host ahead of everyone, so they fill the posts before anyone
            // new is appointed. Fitness is computed once per lord rather than per
            // comparison.
            Dictionary<MobileParty, float> fitness = new Dictionary<MobileParty, float>(attackers.Count);
            foreach (MobileParty attacker in attackers)
            {
                fitness[attacker] = MarshalFitness(kingdom, attacker);
            }
            // A lord already leading a host keeps the post regardless of the day's
            // ranking. Gathering an army takes longer than a day, and stripping the
            // appointment mid-muster would leave the host half-formed - the same
            // flapping the target hysteresis prevents.
            int appointed = MarshalPlanner.RankForPosts(attackers, LeadsHost, party => fitness[party], marshalCount);

            // Published into CommandBehavior when chain of command is on, so
            // IsMarshal(Hero) covers today's offensive marshals too (SPEC step 16).
            List<Hero> appointedHeroes = settings.EnableChainOfCommand ? new List<Hero>() : null;
            for (int i = 0; i < attackers.Count; i++)
            {
                MobileParty party = attackers[i];
                bool isMarshal = i < appointed;

                if (isMarshal)
                {
                    _marshals.Add(party);
                    appointedHeroes?.Add(party.LeaderHero);
                }
            }

            if (settings.EnableChainOfCommand)
            {
                CommandBehavior.PublishOffenseHolders(kingdom, appointedHeroes);
            }

            return appointed;
        }

        private static bool LeadsHost(MobileParty party)
        {
            return party.Army != null && party.Army.LeaderParty == party;
        }

        private static float MarshalFitness(Kingdom kingdom, MobileParty party)
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            bool isRuler = kingdom.Leader != null && party.LeaderHero == kingdom.Leader;
            return MarshalPlanner.MarshalSuitability(
                party.Party.EstimatedStrength,
                party.LeaderHero.GetTraitLevel(DefaultTraits.Valor),
                isRuler,
                settings.ValorWeight,
                settings.RulerBonus);
        }

        /// <summary>
        /// Lord parties whose posture we may set: no player main party, no
        /// attached army members (they follow their leader), no disbanding parties.
        /// The player's own clan parties are only included when opted in.
        /// </summary>
        private void CollectCandidates(Kingdom kingdom, CoherentWarAISettings settings)
        {
            _candidates.Clear();
            _scores.Clear();

            foreach (WarPartyComponent component in kingdom.WarPartyComponents)
            {
                MobileParty party = component?.MobileParty;
                if (!IsEligibleCandidate(party, settings))
                {
                    continue;
                }

                _candidates.Add(party);
                _scores.Add(PosturePlanner.AggressionScore(
                    party.Party.EstimatedStrength,
                    party.LeaderHero.GetTraitLevel(DefaultTraits.Valor),
                    settings.ValorWeight));
            }
        }

        /// <summary>
        /// The candidate filter above, exposed so <see cref="CommandBehavior"/> can
        /// widen the pool for domain holders (Naval, and eventually Defense) without
        /// duplicating it - <c>AppointMarshals</c>' own pool stays the day's
        /// aggressive bucket only, which is correct for Offense but not for other
        /// domains (SPEC step 16 note).
        /// </summary>
        internal static bool IsEligibleCandidate(MobileParty party, CoherentWarAISettings settings)
        {
            // Army members follow the army leader; only the leader decides.
            return IsSteerable(party, settings) && !FollowsOtherArmy(party);
        }

        /// <summary>
        /// Whether a party the pass did not post today keeps yesterday's posture.
        ///
        /// Only one skip qualifies: following someone else's army. Such a lord is
        /// still the mod's to steer and acts on his own posture the moment the army
        /// releases him - often mid-day, before the next pass - just as his v1.4.8
        /// objective stuck to him. Every other skip means the posture no longer
        /// applies and the entry is dropped: the party is gone, disbanding or
        /// leaderless, it is the player's (or an opted-out player-clan party), or its
        /// realm is gone or it has left the kingdom system altogether. A party
        /// created after the pass has no posture to carry and reads Neutral until the
        /// next one, as a new party did in v1.4.8.
        /// </summary>
        private static bool KeepsPosture(MobileParty party, CoherentWarAISettings settings)
        {
            return IsSteerable(party, settings)
                && FollowsOtherArmy(party)
                && party.MapFaction is Kingdom kingdom
                && !kingdom.IsEliminated;
        }

        private static bool IsSteerable(MobileParty party, CoherentWarAISettings settings)
        {
            if (party == null || party == MobileParty.MainParty || !party.IsActive || party.Party == null)
            {
                return false;
            }
            if (party.IsDisbanding || party.LeaderHero == null)
            {
                return false;
            }
            if (party.LeaderHero.Clan == Clan.PlayerClan && !settings.ManagePlayerClanParties)
            {
                return false;
            }
            return true;
        }

        private static bool FollowsOtherArmy(MobileParty party)
        {
            return party.Army != null && party.Army.LeaderParty != party;
        }

        /// <summary>
        /// How much of the realm is under threat, 0..1: the mean threat of its
        /// fortifications (<see cref="PosturePlanner.FiefThreat"/>; a fief under siege
        /// or facing an enemy at parity with its defence counts fully). Exposed so
        /// other behaviours can ask whether the realm has a war on its hands.
        /// </summary>
        public static float GetThreatRatio(Kingdom kingdom)
        {
            return kingdom == null ? 0f : CalculateThreatRatio(kingdom);
        }

        private static readonly ThreatenedFiefCache<Kingdom, Settlement> ThreatenedCache
            = new ThreatenedFiefCache<Kingdom, Settlement>();

        private static int Today
        {
            get { return (int)CampaignTime.Now.ToDays; }
        }

        private static void StoreThreatenedFiefs(Kingdom kingdom, List<ThreatenedFief<Settlement>> threatened)
        {
            ThreatenedFiefs.SortByUrgency(threatened);
            ThreatenedCache.Store(kingdom, Today, threatened);
        }

        /// <summary>
        /// The realm's threatened fortifications with their reason (siege, or enemy before
        /// the gate), most urgent first. Measured once per game day - by the posture pass,
        /// or on first request - and served from that cache afterwards. Read-only.
        /// </summary>
        public static IReadOnlyList<ThreatenedFief<Settlement>> GetThreatenedFiefs(Kingdom kingdom)
        {
            if (kingdom == null || Campaign.Current == null)
            {
                return new ThreatenedFief<Settlement>[0];
            }
            if (ThreatenedCache.TryGet(kingdom, Today, out List<ThreatenedFief<Settlement>> cached))
            {
                return cached;
            }
            List<ThreatenedFief<Settlement>> measured = new List<ThreatenedFief<Settlement>>();
            CalculateThreatRatio(kingdom, measured);
            StoreThreatenedFiefs(kingdom, measured);
            return measured;
        }

        private static float CalculateThreatRatio(Kingdom kingdom, List<ThreatenedFief<Settlement>> threatened = null)
        {
            // Measured with the garrison's own threat measure (T-0143), not vanilla's
            // NearbyLand/NavalThreatIntensity: that counts bandits and the realm's own
            // alarmed caravans and villagers, has no fixed scale and saturates, so a
            // bandit problem read as an invasion and kept the realm on the defensive.
            // Only hostile lord parties and armies count, against the fief's defence.
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            bool atWar = kingdom.FactionsAtWarWith.Count > 0;

            int total = 0;
            float summed = 0f;

            foreach (Settlement settlement in kingdom.Settlements)
            {
                if (!settlement.IsFortification)
                {
                    continue;
                }
                total++;

                bool underSiege = settlement.IsUnderSiege;
                // The measure is only taken where it can change the answer.
                float activeThreat = 0f;
                if (!underSiege && atWar && settings != null)
                {
                    // Same crash guard as the garrison model, whose measure this is:
                    // a fief that cannot be measured counts as unthreatened instead of
                    // throwing out of an hourly tick (bandit hunt) into the campaign.
                    try
                    {
                        activeThreat = CoherentGarrisonModel.EstimateActiveThreat(settlement, settings, null);
                    }
                    catch (Exception exception)
                    {
                        WarAiLog.ErrorOnce("Posture.CalculateThreatRatio", exception);
                    }
                }
                summed += PosturePlanner.FiefThreat(underSiege, atWar, activeThreat);
                if (threatened != null
                    && ThreatenedFiefs.TryClassify(underSiege, atWar, activeThreat, out FiefThreatReason reason, out float fiefThreat))
                {
                    threatened.Add(new ThreatenedFief<Settlement>(settlement, reason, fiefThreat));
                }
            }

            return PosturePlanner.ThreatRatio(summed, total);
        }
    }
}
