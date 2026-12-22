using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Carries word of enemy forces between a realm's lords.
    ///
    /// Vanilla AI is omniscient - every lord scores every target from perfect
    /// knowledge of the whole map. This makes knowledge local instead: a force is
    /// noticed by whoever is near enough to see it, and word spreads outward at the
    /// speed a rider could carry it. A realm therefore learns of an invasion late
    /// and nearest-first, and concentrates its defence around where the enemy was
    /// actually reported rather than everywhere at once.
    ///
    /// The reports feed the defensive patrolling score, so lords drift toward
    /// threatened ground of their own accord. Nothing here commands a party.
    /// </summary>
    public class SightingNetworkBehavior : CampaignBehaviorBase
    {
        private class Sighting
        {
            public IFaction Observer;
            public IFaction Seen;

            /// <summary>The force that was seen - an army's leader, or a lone party.</summary>
            public MobileParty Party;

            public CampaignVec2 Where;
            public float EnemyStrength;

            /// <summary>Whether that force was visibly committed to something when seen.</summary>
            public bool WasTiedDown;

            /// <summary>What the observer's scout was worth, 0..1.</summary>
            public float Confidence;

            public CampaignTime When;

            /// <summary>
            /// The other parties marching in <see cref="Party"/>'s army when it was seen,
            /// or null for a lone party. Their strength is already in
            /// <see cref="EnemyStrength"/>, so any older report of them on their own is
            /// superseded (<see cref="SightingTally{TSource}.Absorb"/>).
            /// </summary>
            public List<MobileParty> Members;
        }

        /// <summary>Offers a sighting to a tally and supersedes older solo reports of the army's members.</summary>
        private static void OfferTo(SightingTally<MobileParty> tally, Sighting sighting, float hoursAgo, float value)
        {
            tally.Offer(sighting.Party, hoursAgo, value);
            if (sighting.Members == null)
            {
                return;
            }
            for (int i = 0; i < sighting.Members.Count; i++)
            {
                tally.Absorb(sighting.Members[i], hoursAgo);
            }
        }

        /// <summary>
        /// What each realm believes about how much of an enemy's strength is tied
        /// up, keyed by observer and observed - because belief is not shared.
        /// </summary>
        private static Dictionary<IFaction, Dictionary<IFaction, float>> _believedDistraction
            = new Dictionary<IFaction, Dictionary<IFaction, float>>();

        /// <summary>
        /// How much of an enemy's strength this realm has actually seen tied up
        /// elsewhere, as a share of that enemy's known total.
        ///
        /// Only what scouts have reported counts. A realm cannot exploit an opening
        /// it has not noticed, and letting it do so would give back with one hand
        /// the omniscience the sighting network takes away with the other.
        /// </summary>
        public static float BelievedDistraction(IFaction observer, IFaction observed)
        {
            if (observer == null || observed == null)
            {
                return 0f;
            }
            if (!_believedDistraction.TryGetValue(observer, out Dictionary<IFaction, float> beliefs))
            {
                return 0f;
            }
            return beliefs.TryGetValue(observed, out float ratio) ? ratio : 0f;
        }

        private static readonly List<Sighting> Sightings = new List<Sighting>();

        /// <summary>Reported threat per settlement, rebuilt as reports age and spread.</summary>
        private static Dictionary<Settlement, float> _reportedThreat = new Dictionary<Settlement, float>();

        /// <summary>
        /// When each realm last had a party within sight of each foreign settlement.
        /// Kept per observer, because knowing a place is not something realms share.
        /// </summary>
        private static readonly Dictionary<IFaction, Dictionary<Settlement, CampaignTime>> LastObserved
            = new Dictionary<IFaction, Dictionary<Settlement, CampaignTime>>();

        /// <summary>
        /// Hours since this realm last had eyes on that settlement, or -1 if it
        /// never has. Used to keep lords from marching confidently on places they
        /// know nothing about.
        /// </summary>
        public static float HoursSinceObserved(IFaction observer, Settlement settlement)
        {
            if (observer == null || settlement == null)
            {
                return -1f;
            }
            if (!LastObserved.TryGetValue(observer, out Dictionary<Settlement, CampaignTime> seen))
            {
                return -1f;
            }
            return seen.TryGetValue(settlement, out CampaignTime when) ? when.ElapsedHoursUntilNow : -1f;
        }

        /// <summary>
        /// How alarming the reports reaching this settlement are. Zero when nothing
        /// has been reported, or when no report has arrived here yet.
        /// </summary>
        public static float ReportedThreatAt(Settlement settlement)
        {
            if (settlement == null)
            {
                return 0f;
            }
            return _reportedThreat.TryGetValue(settlement, out float threat) ? threat : 0f;
        }

        /// <summary>
        /// The enemy forces this settlement's realm knows about near it: sightings by the
        /// realm's own lords that word has had time to carry here (the same rule
        /// <see cref="SpreadToSettlements"/> applies) and that lie within the report reach.
        /// Each force once, by the latest report; a party last seen inside an army is left
        /// out, its strength being part of the army's. Empty when the network is off.
        /// </summary>
        internal static void CollectKnownEnemiesNear(Settlement settlement, List<KnownEnemyGroup> into)
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settlement?.MapFaction == null || Sightings.Count == 0 || settings == null
                || !settings.EnableSightingNetwork || Campaign.Current == null)
            {
                return;
            }

            float distanceUnit = Campaign.Current.GetAverageDistanceBetweenClosestTwoTownsWithNavigationType(
                MobileParty.NavigationType.Default);
            if (distanceUnit <= 0f)
            {
                return;
            }
            float reach = distanceUnit * settings.SightingReachFactor;
            Vec2 here = settlement.Position.ToVec2();

            Dictionary<MobileParty, Sighting> latest = new Dictionary<MobileParty, Sighting>();
            Dictionary<MobileParty, float> absorbedHoursAgo = new Dictionary<MobileParty, float>();
            foreach (Sighting sighting in Sightings)
            {
                if (sighting.Observer != settlement.MapFaction || sighting.Party == null)
                {
                    continue;
                }
                float hours = sighting.When.ElapsedHoursUntilNow;
                float distance = here.Distance(sighting.Where.ToVec2());
                if (distance > reach || !SightingNetwork.HasReached(distance, hours, settings.SightingRelaySpeed, distanceUnit))
                {
                    continue;
                }

                if (!latest.TryGetValue(sighting.Party, out Sighting held) || sighting.When >= held.When)
                {
                    latest[sighting.Party] = sighting;
                }
                if (sighting.Members != null)
                {
                    foreach (MobileParty member in sighting.Members)
                    {
                        if (!absorbedHoursAgo.TryGetValue(member, out float seenInArmy) || hours < seenInArmy)
                        {
                            absorbedHoursAgo[member] = hours;
                        }
                    }
                }
            }

            foreach (KeyValuePair<MobileParty, Sighting> entry in latest)
            {
                Sighting sighting = entry.Value;
                if (absorbedHoursAgo.TryGetValue(entry.Key, out float absorbed)
                    && sighting.When.ElapsedHoursUntilNow >= absorbed)
                {
                    continue;
                }
                string name = sighting.Party.LeaderHero?.Name?.ToString() ?? sighting.Party.Name?.ToString() ?? string.Empty;
                into.Add(new KnownEnemyGroup(name, sighting.EnemyStrength, here.Distance(sighting.Where.ToVec2())));
            }
            into.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        }

        private static readonly Dictionary<MobileParty, Sighting> KnownLatestScratch = new Dictionary<MobileParty, Sighting>();
        private static readonly Dictionary<MobileParty, float> KnownAbsorbedScratch = new Dictionary<MobileParty, float>();

        /// <summary>
        /// The enemy forces this realm itself knows about: its own lords' reports (knowledge
        /// only - never the live map), each force once by its latest report, a party last
        /// seen inside an army left out, destroyed or disbanded forces left out. Under the
        /// network's own relay rule (<see cref="SightingNetwork.HasReached"/>, as in
        /// <see cref="CollectKnownEnemiesNear"/>) a report counts as known once word has
        /// reached at least one settlement of the realm, so a far lord's sighting is not
        /// realm-wide knowledge at once. Read-only; appends to <paramref name="into"/>,
        /// newest first. <paramref name="maxAgeHours"/> (when above 0) and
        /// <paramref name="armiesOnly"/> are applied before any name or DTO is built.
        /// Empty when the network is off.
        /// </summary>
        public static void CollectKnownSightings(Kingdom realm, List<KnownSighting> into, float maxAgeHours = 0f, bool armiesOnly = false)
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (realm == null || into == null || Sightings.Count == 0 || settings == null
                || !settings.EnableSightingNetwork || Campaign.Current == null)
            {
                return;
            }
            float distanceUnit = Campaign.Current.GetAverageDistanceBetweenClosestTwoTownsWithNavigationType(
                MobileParty.NavigationType.Default);
            if (distanceUnit <= 0f)
            {
                return;
            }

            Dictionary<MobileParty, Sighting> latest = KnownLatestScratch;
            Dictionary<MobileParty, float> absorbedHoursAgo = KnownAbsorbedScratch;
            latest.Clear();
            absorbedHoursAgo.Clear();
            int first = into.Count;
            // Static scratch: always emptied again, even if a sighting throws, so no party outlives a campaign.
            try
            {
                foreach (Sighting sighting in Sightings)
                {
                    if (sighting.Observer != realm || sighting.Party == null || !sighting.Party.IsActive)
                    {
                        continue;
                    }
                    float hours = sighting.When.ElapsedHoursUntilNow;
                    if (maxAgeHours > 0f && hours > maxAgeHours)
                    {
                        continue;
                    }
                    if (!latest.TryGetValue(sighting.Party, out Sighting held) || sighting.When >= held.When)
                    {
                        latest[sighting.Party] = sighting;
                    }
                    if (sighting.Members != null)
                    {
                        foreach (MobileParty member in sighting.Members)
                        {
                            if (!absorbedHoursAgo.TryGetValue(member, out float seenInArmy) || hours < seenInArmy)
                            {
                                absorbedHoursAgo[member] = hours;
                            }
                        }
                    }
                }

                foreach (KeyValuePair<MobileParty, Sighting> entry in latest)
                {
                    Sighting sighting = entry.Value;
                    if (armiesOnly && sighting.Members == null)
                    {
                        continue;
                    }
                    float age = sighting.When.ElapsedHoursUntilNow;
                    if (absorbedHoursAgo.TryGetValue(entry.Key, out float absorbed) && age >= absorbed)
                    {
                        continue;
                    }
                    Vec2 spot = sighting.Where.ToVec2();
                    if (!WordHasReachedRealm(realm, spot, age, settings, distanceUnit))
                    {
                        continue;
                    }
                    string name = sighting.Party.LeaderHero?.Name?.ToString() ?? sighting.Party.Name?.ToString() ?? string.Empty;
                    string id = sighting.Party.LeaderHero?.StringId ?? sighting.Party.StringId;
                    into.Add(new KnownSighting(id, name, sighting.Members != null, sighting.EnemyStrength, spot.x, spot.y, age));
                }
            }
            finally
            {
                latest.Clear();
                absorbedHoursAgo.Clear();
            }
            into.Sort(first, into.Count - first, SightingAgeComparer.Instance);
        }

        private static bool WordHasReachedRealm(Kingdom realm, Vec2 spot, float hoursAgo, CoherentWarAISettings settings, float distanceUnit)
        {
            foreach (Settlement settlement in realm.Settlements)
            {
                if (SightingNetwork.HasReached(spot.Distance(settlement.Position.ToVec2()), hoursAgo,
                    settings.SightingRelaySpeed, distanceUnit))
                {
                    return true;
                }
            }
            return false;
        }

        private sealed class SightingAgeComparer : IComparer<KnownSighting>
        {
            public static readonly SightingAgeComparer Instance = new SightingAgeComparer();

            public int Compare(KnownSighting a, KnownSighting b)
            {
                return a.AgeHours.CompareTo(b.AgeHours);
            }
        }

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        /// <summary>Reports are observations, re-made from live state; nothing to save.</summary>
        public override void SyncData(IDataStore dataStore)
        {
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            ResetCampaignState();
        }

        /// <summary>Drops the static per-campaign state, at session launch and at game end (T-0183).</summary>
        internal static void ResetCampaignState()
        {
            Sightings.Clear();
            _reportedThreat = new Dictionary<Settlement, float>();
            _believedDistraction = new Dictionary<IFaction, Dictionary<IFaction, float>>();
            LastObserved.Clear();
            KnownLatestScratch.Clear();
            KnownAbsorbedScratch.Clear();
        }

        /// <summary>
        /// Notes foreign settlements this party can currently see. Riding past a
        /// castle is how a realm learns what is there - and not having ridden past
        /// is why it should be wary of marching on one.
        /// </summary>
        private static void NoteSettlementsInSight(MobileParty observer, float spotRadius)
        {
            IFaction faction = observer.MapFaction;
            if (faction == null)
            {
                return;
            }

            LocatableSearchData<Settlement> data = Settlement.StartFindingLocatablesAroundPosition(
                observer.Position.ToVec2(), spotRadius);

            for (Settlement settlement = Settlement.FindNextLocatable(ref data);
                 settlement != null;
                 settlement = Settlement.FindNextLocatable(ref data))
            {
                // Villages count as much as castles here: raids are scored through
                // the same path as sieges, so tracking only fortifications would
                // leave every village permanently unknown - which would turn the
                // knowledge weight into a flat penalty on all raiding rather than a
                // distinction between ground we watch and ground we do not.
                if (settlement.IsHideout || !(settlement.IsFortification || settlement.IsVillage)
                    || settlement.MapFaction == faction)
                {
                    continue;
                }

                if (!LastObserved.TryGetValue(faction, out Dictionary<Settlement, CampaignTime> seen))
                {
                    seen = new Dictionary<Settlement, CampaignTime>();
                    LastObserved[faction] = seen;
                }
                seen[settlement] = CampaignTime.Now;
            }
        }

        /// <summary>
        /// The Scouting skill of whoever scouts for this party - its designated
        /// scout if it has one, otherwise its leader, who is doing the job himself
        /// whether he is suited to it or not.
        /// </summary>
        private static float ScoutingSkillOf(MobileParty party, CoherentWarAISettings settings)
        {
            if (!settings.EnableScoutSkill)
            {
                // Treated as thoroughly competent, so the feature switches off into
                // uniform behaviour rather than into universal blindness.
                return ScoutingQuality.AccomplishedSkill;
            }

            Hero scout = party.EffectiveScout ?? party.LeaderHero;
            return scout?.GetSkillValue(DefaultSkills.Scouting) ?? 0f;
        }

        /// <summary>
        /// Works out what each realm believes about its enemies being committed
        /// elsewhere, from what its own scouts reported.
        ///
        /// A realm's overall size is common knowledge - you can see how many castles
        /// a kingdom holds. Where its army happens to be this week is not, and that
        /// is the part that has to be observed. So belief is the strength seen tied
        /// down, measured against a total that needs no scouting.
        /// </summary>
        private static void FormBeliefsAboutDistraction(CoherentWarAISettings settings)
        {
            // Each force counts once, by the latest report about it: an army seen
            // every hour by several lords is still one army, and word that it has
            // since got free supersedes word that it was pinned down.
            Dictionary<IFaction, Dictionary<IFaction, SightingTally<MobileParty>>> tallies
                = new Dictionary<IFaction, Dictionary<IFaction, SightingTally<MobileParty>>>();

            foreach (Sighting sighting in Sightings)
            {
                if (sighting.Observer == null || sighting.Seen == null)
                {
                    continue;
                }
                // Stale reports say nothing about where an army is now.
                float hours = sighting.When.ElapsedHoursUntilNow;
                if (SightingNetwork.Freshness(hours, settings.SightingLifetimeHours) <= 0f)
                {
                    continue;
                }

                if (!tallies.TryGetValue(sighting.Observer, out Dictionary<IFaction, SightingTally<MobileParty>> byEnemy))
                {
                    byEnemy = new Dictionary<IFaction, SightingTally<MobileParty>>();
                    tallies[sighting.Observer] = byEnemy;
                }
                if (!byEnemy.TryGetValue(sighting.Seen, out SightingTally<MobileParty> tally))
                {
                    tally = new SightingTally<MobileParty>();
                    byEnemy[sighting.Seen] = tally;
                }

                // Weighted by how good the scout was: a doubtful report of an army
                // being pinned down is a weaker basis for staking a campaign on.
                float tiedDown = sighting.WasTiedDown ? sighting.EnemyStrength * sighting.Confidence : 0f;
                OfferTo(tally, sighting, hours, tiedDown);
            }

            // Convert the observed totals into shares of each enemy's known size.
            Dictionary<IFaction, Dictionary<IFaction, float>> fresh
                = new Dictionary<IFaction, Dictionary<IFaction, float>>();
            foreach (KeyValuePair<IFaction, Dictionary<IFaction, SightingTally<MobileParty>>> observer in tallies)
            {
                Dictionary<IFaction, float> beliefs = new Dictionary<IFaction, float>();
                foreach (KeyValuePair<IFaction, SightingTally<MobileParty>> enemy in observer.Value)
                {
                    beliefs[enemy.Key] = ForceCommitment.DistractionRatio(
                        enemy.Key.CurrentTotalStrength, enemy.Value.Total);
                }
                fresh[observer.Key] = beliefs;
            }

            _believedDistraction = fresh;
        }

        private void OnHourlyTick()
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableSightingNetwork)
            {
                if (Sightings.Count > 0)
                {
                    Sightings.Clear();
                    _reportedThreat = new Dictionary<Settlement, float>();
                }
                return;
            }

            float distanceUnit = Campaign.Current.GetAverageDistanceBetweenClosestTwoTownsWithNavigationType(
                MobileParty.NavigationType.Default);
            if (distanceUnit <= 0f)
            {
                return;
            }

            ExpireOldSightings(settings);
            ForgetDeadRealms();
            RecordNewSightings(settings, distanceUnit);
            SpreadToSettlements(settings, distanceUnit);
            FormBeliefsAboutDistraction(settings);
        }

        /// <summary>
        /// Drops what destroyed realms knew. Nothing reads it once they are gone, so
        /// this is only about not carrying every clan that ever formed and fell for
        /// the rest of a long campaign.
        /// </summary>
        private static void ForgetDeadRealms()
        {
            List<IFaction> gone = null;
            foreach (KeyValuePair<IFaction, Dictionary<Settlement, CampaignTime>> pair in LastObserved)
            {
                if (pair.Key == null || pair.Key.IsEliminated)
                {
                    if (gone == null)
                    {
                        gone = new List<IFaction>();
                    }
                    gone.Add(pair.Key);
                }
            }

            if (gone == null)
            {
                return;
            }
            foreach (IFaction faction in gone)
            {
                LastObserved.Remove(faction);
            }
        }

        private static void ExpireOldSightings(CoherentWarAISettings settings)
        {
            for (int i = Sightings.Count - 1; i >= 0; i--)
            {
                if (SightingNetwork.Freshness(Sightings[i].When.ElapsedHoursUntilNow,
                        settings.SightingLifetimeHours) <= 0f)
                {
                    Sightings.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Notes enemy armies that someone is close enough to have seen. Only
        /// forces worth reporting: a lone lord riding past is not an invasion.
        /// </summary>
        private static void RecordNewSightings(CoherentWarAISettings settings, float distanceUnit)
        {
            float baseRadius = distanceUnit * settings.SightingSpotRadiusFactor;

            // One report per realm and force each hour. Every lord near an army sees
            // it - all the more so lords riding together - and repeating the same
            // report adds nothing but entries; the best scout's account is kept.
            Dictionary<IFaction, Dictionary<MobileParty, Sighting>> thisHour
                = new Dictionary<IFaction, Dictionary<MobileParty, Sighting>>();

            foreach (MobileParty observer in MobileParty.AllLordParties)
            {
                if (observer == null || !observer.IsActive || observer.MapFaction == null)
                {
                    continue;
                }

                // A party sees as far as whoever scouts for it. Vanilla applies this
                // to the player's sight range but not to AI decisions, so an army
                // led by a gifted scout currently notices no more than one led by
                // nobody in particular.
                float scouting = ScoutingSkillOf(observer, settings);
                if (settings.EnableScoutSkill)
                {
                    WarAiLog.Count(DayFeatures.ScoutSkill, DaySummary.Decisions);
                    if (scouting < ScoutingQuality.AccomplishedSkill)
                    {
                        WarAiLog.Count(DayFeatures.ScoutSkill, DayFeatures.BelowPar);
                    }
                }
                float spotRadius = baseRadius * ScoutingQuality.ReachMultiplier(scouting, settings.ScoutingReachBonus);
                float confidence = ScoutingQuality.Confidence(scouting, settings.ScoutingMinimumConfidence);

                NoteSettlementsInSight(observer, spotRadius);

                LocatableSearchData<MobileParty> data = MobileParty.StartFindingLocatablesAroundPosition(
                    observer.Position.ToVec2(), spotRadius);

                for (MobileParty seen = MobileParty.FindNextLocatable(ref data);
                     seen != null;
                     seen = MobileParty.FindNextLocatable(ref data))
                {
                    if (seen?.Party == null || !seen.IsActive || seen.MapFaction == null)
                    {
                        continue;
                    }
                    if (!seen.MapFaction.IsAtWarWith(observer.MapFaction))
                    {
                        continue;
                    }

                    // Only the leader of an army is reported, or its strength would
                    // be counted once per attached party.
                    if (seen.Army != null && seen.Army.LeaderParty != seen)
                    {
                        continue;
                    }

                    float strength = seen.Army != null && seen.Army.LeaderParty == seen
                        ? seen.Army.EstimatedStrength
                        : seen.Party.EstimatedStrength;

                    if (strength < settings.SightingMinimumStrength)
                    {
                        continue;
                    }

                    if (!thisHour.TryGetValue(observer.MapFaction, out Dictionary<MobileParty, Sighting> seenThisHour))
                    {
                        seenThisHour = new Dictionary<MobileParty, Sighting>();
                        thisHour[observer.MapFaction] = seenThisHour;
                    }
                    if (seenThisHour.TryGetValue(seen, out Sighting already))
                    {
                        if (confidence > already.Confidence)
                        {
                            already.Confidence = confidence;
                        }
                        continue;
                    }

                    Sighting sighting = new Sighting
                    {
                        Observer = observer.MapFaction,
                        Seen = seen.MapFaction,
                        Party = seen,
                        Where = seen.Position,
                        EnemyStrength = strength,
                        WasTiedDown = WarCoordinatorBehavior.IsTiedDown(seen),
                        Confidence = confidence,
                        When = CampaignTime.Now,
                        Members = ArmyMembersOf(seen)
                    };
                    seenThisHour[seen] = sighting;
                    Sightings.Add(sighting);
                }
            }
        }

        /// <summary>
        /// The parties already marching with the army <paramref name="leader"/> leads, or
        /// null if he leads none. Only attached parties: <c>Army.EstimatedStrength</c>
        /// counts the leader and his <c>AttachedParties</c>, not parties called to the
        /// army that are still on their way (<c>Army.Parties</c> with
        /// <c>AttachedTo == null</c>). Absorbing those would drop a report whose
        /// strength the army report does not carry.
        /// </summary>
        private static List<MobileParty> ArmyMembersOf(MobileParty leader)
        {
            if (leader.Army == null || leader.Army.LeaderParty != leader)
            {
                return null;
            }
            List<MobileParty> members = new List<MobileParty>(leader.AttachedParties.Count);
            foreach (MobileParty member in leader.AttachedParties)
            {
                if (member != null)
                {
                    members.Add(member);
                }
            }
            return members;
        }

        /// <summary>
        /// Works out how alarming the reports that have reached each settlement are.
        /// A settlement only counts a report once word could plausibly have got
        /// there, which is what makes the realm react outward from the sighting.
        /// </summary>
        private static void SpreadToSettlements(CoherentWarAISettings settings, float distanceUnit)
        {
            Dictionary<Settlement, float> fresh = new Dictionary<Settlement, float>();
            if (Sightings.Count == 0)
            {
                _reportedThreat = fresh;
                return;
            }

            float reach = distanceUnit * settings.SightingReachFactor;

            // Each force counts once per settlement, by the latest report about it
            // that has reached there - older reports have travelled further, so which
            // one that is differs from place to place.
            SightingTally<MobileParty> tally = new SightingTally<MobileParty>();

            foreach (Settlement settlement in Settlement.All)
            {
                if (settlement == null || !settlement.IsFortification || settlement.MapFaction == null)
                {
                    continue;
                }

                tally.Clear();
                for (int i = 0; i < Sightings.Count; i++)
                {
                    Sighting sighting = Sightings[i];

                    // Only the realm that saw it - and its allies - act on it.
                    if (sighting.Observer != settlement.MapFaction)
                    {
                        continue;
                    }

                    float hours = sighting.When.ElapsedHoursUntilNow;
                    float distance = settlement.Position.ToVec2().Distance(sighting.Where.ToVec2());

                    if (!SightingNetwork.HasReached(distance, hours, settings.SightingRelaySpeed, distanceUnit))
                    {
                        continue;
                    }

                    OfferTo(tally, sighting, hours, SightingNetwork.ThreatToPlace(
                        sighting.EnemyStrength, distance, reach, hours, settings.SightingLifetimeHours)
                        * sighting.Confidence);
                }

                float total = tally.Total;
                if (total > 0f)
                {
                    fresh[settlement] = total;
                }
            }

            _reportedThreat = fresh;

            if (fresh.Count > 0)
            {
                WarAiStats.RecordSightings(Sightings.Count, fresh.Count);
            }
        }
    }
}
