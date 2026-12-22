using System;
using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Garrison detachments on patrol (slice G1-b). A threatened border fortress at war
    /// sends part of its garrison out as a leaderless custom party, which patrols around
    /// the fortress, engages clearly weaker enemies and finally merges back into a
    /// garrison. All decisions (trigger, size, caps, end of patrol) come from
    /// <see cref="GuardPatrolPlanner"/>; this class only talks to the engine.
    ///
    /// Persistence uses vanilla containers only (parallel lists keyed by party id), so
    /// the save needs no type definitions of ours; the party itself is a vanilla
    /// CustomPartyComponent. Without the mod such a party would patrol forever, hence
    /// the recall button and the "switch off, wait a day" note in the README.
    /// </summary>
    public class GuardPatrolBehavior : CampaignBehaviorBase
    {
        /// <summary>A target counts as clearly weaker when our strength is at least this multiple of theirs.</summary>
        private const float EngageSuperiority = 1.5f;

        private sealed class Detachment
        {
            public MobileParty Party;
            public Settlement Home;
            public float StartHour;
            public float StartStrength;
            /// <summary>Set once the patrol ended; the fortress the party is walking to.</summary>
            public Settlement Destination;
            /// <summary>Set by the SettlementEntered event; the merge itself waits for the hourly tick.</summary>
            public Settlement Arrived;
            /// <summary>The realm owns no fortress; the party is dissolved in the next hourly tick.</summary>
            public bool DisbandPending;
            /// <summary>Ended, but no own fortress is reachable (all besieged): stays out, logged once.</summary>
            public bool StayingOut;
            /// <summary>Hourly merge attempts that could not empty the rosters (not saved).</summary>
            public int MergeAttempts;
        }

        /// <summary>What one merge moved; kept per fortress for the in-game test.</summary>
        public sealed class MergeRecord
        {
            public int GarrisonMenBefore, GarrisonMenAfter, MenMerged;
            public int GarrisonXpBefore, GarrisonXpAfter, XpMerged;
            public int DungeonPrisonersBefore, DungeonPrisonersAfter, PrisonersMoved;
            public int PatrolMembersLeft, PatrolPrisonersLeft;
        }

        private const int MaxMergeAttempts = 24;

        private static GuardPatrolBehavior _instance;
        private static GuardPatrolBehavior Instance => Campaign.Current != null ? _instance : null;

        private static readonly Dictionary<string, MergeRecord> LastMerges = new Dictionary<string, MergeRecord>();
        private static readonly HashSet<string> DispatchBlockedForTest = new HashSet<string>();
        // Merge records are kept only while a scenario asks for them; inert in normal play.
        private static bool _recordMergesForTest;

        private readonly Dictionary<string, Detachment> _active = new Dictionary<string, Detachment>();
        private bool _bandWarned;

        // Saved form (vanilla containers only), parallel by index.
        private List<string> _savedPartyIds = new List<string>();
        private List<string> _savedHomeIds = new List<string>();
        private List<float> _savedStartHours = new List<float>();
        private List<float> _savedStartStrengths = new List<float>();
        private List<string> _savedDestIds = new List<string>(); // empty string = no destination yet

        // Per-day cache of border fortress counts per realm.
        private readonly Dictionary<Kingdom, int> _borderCount = new Dictionary<Kingdom, int>();
        private int _borderCountDay = -1;

        public override void RegisterEvents()
        {
            _instance = this;
            ClearTestHooks();
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.DailyTickSettlementEvent.AddNonSerializedListener(this, OnDailyTickSettlement);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);
            CampaignEvents.OnSiegeEventStartedEvent.AddNonSerializedListener(this, OnSiegeStarted);
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this, OnSettlementOwnerChanged);
            CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, OnPartyDestroyed);
        }

        public override void SyncData(IDataStore dataStore)
        {
            try
            {
                if (dataStore.IsSaving)
                {
                    _savedPartyIds = new List<string>();
                    _savedHomeIds = new List<string>();
                    _savedStartHours = new List<float>();
                    _savedStartStrengths = new List<float>();
                    _savedDestIds = new List<string>();
                    foreach (KeyValuePair<string, Detachment> entry in _active)
                    {
                        _savedPartyIds.Add(entry.Key);
                        _savedHomeIds.Add(entry.Value.Home.StringId);
                        _savedStartHours.Add(entry.Value.StartHour);
                        _savedStartStrengths.Add(entry.Value.StartStrength);
                        _savedDestIds.Add(entry.Value.Destination?.StringId ?? string.Empty);
                    }
                }

                dataStore.SyncData("cwai_patrol_party_ids", ref _savedPartyIds);
                dataStore.SyncData("cwai_patrol_home_ids", ref _savedHomeIds);
                dataStore.SyncData("cwai_patrol_start_hours", ref _savedStartHours);
                dataStore.SyncData("cwai_patrol_start_strengths", ref _savedStartStrengths);
                dataStore.SyncData("cwai_patrol_dest_ids", ref _savedDestIds);
                // Saves from before the destination was persisted have no such key.
                _savedPartyIds = _savedPartyIds ?? new List<string>();
                _savedHomeIds = _savedHomeIds ?? new List<string>();
                _savedStartHours = _savedStartHours ?? new List<float>();
                _savedStartStrengths = _savedStartStrengths ?? new List<float>();
                _savedDestIds = _savedDestIds ?? new List<string>();
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.SyncData", exception);
            }
        }

        // --- Public queries ---------------------------------------------------------

        /// <summary>
        /// Men currently out on patrol from <paramref name="home"/> (0 when none). Only
        /// detachments still bound to this fortress count - one on its way to another
        /// fortress no longer is "out" from here.
        /// </summary>
        public static int TroopsOut(Settlement home)
        {
            try
            {
                GuardPatrolBehavior self = Instance;
                if (self == null || home == null || self._active.Count == 0)
                {
                    return 0;
                }
                int total = 0;
                foreach (Detachment d in self._active.Values)
                {
                    if (d.Home == home && d.Party != null && d.Party.IsActive && !d.DisbandPending
                        && (d.Destination == null || d.Destination == d.Home))
                    {
                        total += d.Party.MemberRoster.TotalManCount;
                    }
                }
                return total;
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.TroopsOut", exception);
                return 0;
            }
        }

        public static bool TryGetDetachment(Settlement home, out MobileParty party, out float hoursOut)
        {
            party = null;
            hoursOut = 0f;
            try
            {
                GuardPatrolBehavior self = Instance;
                if (self == null || home == null)
                {
                    return false;
                }
                foreach (Detachment d in self._active.Values)
                {
                    if (d.Home == home && d.Party != null && d.Party.IsActive)
                    {
                        party = d.Party;
                        hoursOut = Math.Max(0f, (float)CampaignTime.Now.ToHours - d.StartHour);
                        return true;
                    }
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.TryGetDetachment", exception);
            }
            return false;
        }

        /// <summary>Sends every detachment home (or to the nearest own fortress). Used by the MCM button.</summary>
        public static void RecallAll()
        {
            try
            {
                GuardPatrolBehavior self = Instance;
                WarAiLog.Ui("mod options", "button \"Recall all guard patrols\" pressed: "
                    + (self == null ? "no campaign running, nothing to recall" : self._active.Count + " patrol(s) out"));
                self?.RecallEverything("Recalled");
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.RecallAll", exception);
            }
        }

        /// <summary>In-game test: what the last merge into <paramref name="fortress"/> moved (null when none yet).</summary>
        public static MergeRecord GetLastMergeForTest(Settlement fortress)
        {
            return fortress != null && LastMerges.TryGetValue(fortress.StringId, out MergeRecord record) ? record : null;
        }

        /// <summary>In-game test: forget merge records and unblock all fortresses.</summary>
        public static void ResetTestState()
        {
            LastMerges.Clear();
            DispatchBlockedForTest.Clear();
        }

        /// <summary>In-game test: record (true) or stop recording (false) merge records; off by default.</summary>
        public static void SetRecordMergesForTest(bool record)
        {
            _recordMergesForTest = record;
        }

        /// <summary>Drops the finished campaign's behavior instance and records at game end (T-0183).</summary>
        internal static void ResetCampaignState()
        {
            _instance = null;
            ClearTestHooks();
        }

        private static void ClearTestHooks()
        {
            LastMerges.Clear();
            DispatchBlockedForTest.Clear();
            _recordMergesForTest = false;
        }

        /// <summary>In-game test: stops the natural (daily) dispatch from <paramref name="home"/>; DispatchForTest is unaffected.</summary>
        public static void SetNaturalDispatchBlockedForTest(Settlement home, bool blocked)
        {
            if (home == null)
            {
                return;
            }
            if (blocked)
            {
                DispatchBlockedForTest.Add(home.StringId);
            }
            else
            {
                DispatchBlockedForTest.Remove(home.StringId);
            }
        }

        /// <summary>
        /// In-game test: the men a dispatch from <paramref name="home"/> would send now, using
        /// exactly the pre-checks of DispatchForTest (0 when it would not dispatch).
        /// </summary>
        public static int PlannedSizeForTest(Settlement home)
        {
            try
            {
                GuardPatrolBehavior self = Instance;
                if (self == null || home == null)
                {
                    return 0;
                }
                return self.PlanDispatch(home, true, out _, out _, out int size, out _) ? size : 0;
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.PlannedSizeForTest", exception);
                return 0;
            }
        }

        // --- Player fiefs -----------------------------------------------------------

        private static bool IsPlayerFiefPatrolAllowed(Settlement settlement)
        {
            return DefensePanelBehavior.IsPlayerPatrolEnabled(settlement);
        }

        // --- Session start: restore and adopt ---------------------------------------

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            try
            {
                _active.Clear();
                ClearTestHooks();
                int count = Math.Min(Math.Min(_savedPartyIds.Count, _savedHomeIds.Count),
                    Math.Min(_savedStartHours.Count, _savedStartStrengths.Count));
                _instance = this;

                Dictionary<string, MobileParty> customParties = new Dictionary<string, MobileParty>();
                foreach (MobileParty party in MobileParty.All)
                {
                    if (party.IsActive && party.IsCustomParty)
                    {
                        customParties[party.StringId] = party;
                    }
                }

                for (int i = 0; i < count; i++)
                {
                    Settlement home = Settlement.Find(_savedHomeIds[i]);
                    if (home != null && customParties.TryGetValue(_savedPartyIds[i], out MobileParty party))
                    {
                        string destId = i < _savedDestIds.Count ? _savedDestIds[i] : null;
                        _active[_savedPartyIds[i]] = new Detachment
                        {
                            Party = party,
                            Home = home,
                            StartHour = _savedStartHours[i],
                            StartStrength = _savedStartStrengths[i],
                            Destination = string.IsNullOrEmpty(destId) ? null : Settlement.Find(destId),
                        };
                    }
                }

                // A custom party named like ours but with no entry (entry lost, or a
                // save from before a fix): adopt it and send it home.
                foreach (MobileParty party in customParties.Values)
                {
                    if (_active.ContainsKey(party.StringId) || party.LeaderHero != null)
                    {
                        continue;
                    }
                    Settlement home = FindHomeByName(party);
                    if (home == null)
                    {
                        continue;
                    }
                    Detachment adopted = new Detachment
                    {
                        Party = party,
                        Home = home,
                        StartHour = (float)CampaignTime.Now.ToHours,
                        StartStrength = party.Party.EstimatedStrength,
                    };
                    _active[party.StringId] = adopted;
                    WarAiLog.WriteEvent("Patrol", "adopted " + party.StringId + " of " + home.Name);
                    EndPatrol(adopted, "Adopted", GuardPatrolDestination.Home);
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.OnSessionLaunched", exception);
            }
        }

        /// <summary>
        /// The home fortress of a custom party that carries our patrol name. Language-independent:
        /// the party's home settlement is read from the party, and the name is compared with the
        /// one <see cref="MakeName"/> builds now (both localized in the current language).
        /// </summary>
        private static Settlement FindHomeByName(MobileParty party)
        {
            Settlement home = party.HomeSettlement;
            string name = party.Name?.ToString();
            if (home == null || !home.IsFortification || string.IsNullOrEmpty(name))
            {
                return null;
            }
            return MakeName(home).ToString() == name ? home : null;
        }

        private static TextObject MakeName(Settlement home)
        {
            TextObject name = new TextObject("{=CWAI_GuardPatrolName}{SETTLEMENT} Guard");
            name.SetTextVariable("SETTLEMENT", home.Name);
            return name;
        }

        // --- Daily: dispatch --------------------------------------------------------

        private void OnDailyTickSettlement(Settlement settlement)
        {
            try
            {
                TryDispatch(settlement);
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.OnDailyTickSettlement", exception);
            }
        }

        /// <summary>
        /// In-game test entry point: one dispatch from <paramref name="home"/> that skips the
        /// whole trigger check of rule 1 (threat band, hostile-neighbour requirement and siege
        /// check) and the test dispatch block. Everything else applies as in the daily dispatch:
        /// settings, war, the player's per-fief switch, garrison state, caps, sizes, minimum crew.
        /// Returns the men sent out (0 when nothing was dispatched).
        /// </summary>
        public static int DispatchForTest(Settlement home)
        {
            try
            {
                GuardPatrolBehavior self = Instance;
                if (self == null || home == null)
                {
                    return 0;
                }
                int before = TroopsOut(home);
                self.TryDispatch(home, true);
                return TroopsOut(home) - before;
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.DispatchForTest", exception);
                return 0;
            }
        }

        private void TryDispatch(Settlement home, bool forTest = false)
        {
            if (PlanDispatch(home, forTest, out MobileParty garrison, out Clan ownerClan, out int size, out float threat))
            {
                Dispatch(home, garrison, ownerClan, size, threat, CoherentWarAISettings.Current.PatrolMinDetachment);
            }
        }

        /// <summary>All pre-checks of a dispatch (rules 1-3). True with <paramref name="size"/> men to send.</summary>
        private bool PlanDispatch(Settlement home, bool forTest, out MobileParty garrison, out Clan ownerClan,
            out int size, out float threat)
        {
            garrison = null;
            ownerClan = null;
            size = 0;
            threat = 0f;

            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableGuardPatrols || home?.Town == null || !home.IsFortification)
            {
                return false;
            }
            if (!forTest && DispatchBlockedForTest.Contains(home.StringId))
            {
                return false;
            }

            Kingdom realm = home.MapFaction as Kingdom;
            ownerClan = home.OwnerClan;
            if (realm == null || ownerClan == null || realm.IsEliminated || !IsAtWar(realm))
            {
                return false;
            }
            if (ownerClan == Clan.PlayerClan && !IsPlayerFiefPatrolAllowed(home))
            {
                return false;
            }

            garrison = home.Town.GarrisonParty;
            if (garrison == null || !garrison.IsActive || garrison.MapEvent != null)
            {
                return false;
            }

            int activeAtFortress = 0;
            int activeInRealm = 0;
            foreach (Detachment d in _active.Values)
            {
                if (d.Home == home)
                {
                    activeAtFortress++;
                }
                if (d.Party.MapFaction == realm)
                {
                    activeInRealm++;
                }
            }
            int borderFortresses = BorderFortressCount(realm);
            if (!GuardPatrolPlanner.CapsAllow(activeAtFortress, activeInRealm, borderFortresses, _active.Count, settings.PatrolMapCap))
            {
                return false;
            }

            CoherentGarrisonModel.CountNeighbors(home, realm, out int foreign, out int friendly, out int hostile);
            threat = CoherentGarrisonModel.EstimateActiveThreat(home, settings, null);
            if (!GuardPatrolPlanner.NormalizeBand(settings.PatrolBandLow, settings.PatrolBandHigh, out float bandLow, out float bandHigh)
                && !_bandWarned)
            {
                _bandWarned = true;
                WarAiLog.WriteEvent("Patrol", "PatrolBandLow " + settings.PatrolBandLow + " is above PatrolBandHigh "
                    + settings.PatrolBandHigh + ": using the defaults");
            }
            if (!forTest && !GuardPatrolPlanner.ShouldDispatch(true, hostile > 0, home.IsUnderSiege, threat, bandLow, bandHigh))
            {
                return false;
            }

            // Healthy only: wounded men are never detached (TakeHealthyRegulars), so counting them would
            // plan a size that Dispatch then aborts daily.
            int regulars = garrison.MemberRoster.TotalRegulars - garrison.MemberRoster.TotalWoundedRegulars;
            // Same target the defense panel shows: vanilla ideal x our multiplier, in men.
            int targetSize = CoherentGarrisonModel.TargetMen(home, garrison);
            if (targetSize <= 0)
            {
                return false;
            }
            int vanillaMinimum = home.IsTown ? GuardPatrolPlanner.VanillaMinimumTown : GuardPatrolPlanner.VanillaMinimumCastle;
            size = GuardPatrolPlanner.DetachmentSize(regulars, vanillaMinimum, targetSize,
                settings.PatrolMaxGarrisonShare, GuardPatrolPlanner.DefaultTargetSizeShare, settings.PatrolMinDetachment);
            return size > 0;
        }

        private static bool IsAtWar(Kingdom realm)
        {
            foreach (Kingdom other in Kingdom.All)
            {
                if (other != realm && !other.IsEliminated && realm.IsAtWarWith(other))
                {
                    return true;
                }
            }
            return false;
        }

        private int BorderFortressCount(Kingdom realm)
        {
            int day = (int)CampaignTime.Now.ToDays;
            if (day != _borderCountDay)
            {
                _borderCount.Clear();
                _borderCountDay = day;
            }
            if (_borderCount.TryGetValue(realm, out int cached))
            {
                return cached;
            }
            int count = 0;
            foreach (Settlement settlement in realm.Settlements)
            {
                if (settlement.IsFortification && settlement.Town != null)
                {
                    CoherentGarrisonModel.CountNeighbors(settlement, realm, out int f, out int fr, out int hostile);
                    if (hostile > 0)
                    {
                        count++;
                    }
                }
            }
            _borderCount[realm] = count;
            return count;
        }

        private void Dispatch(Settlement home, MobileParty garrison, Clan ownerClan, int size, float threat, int minDetachment)
        {
            TroopRoster detached = TroopRoster.CreateDummyTroopRoster();
            int taken = TakeHealthyRegulars(garrison.MemberRoster, detached, size);
            if (taken <= 0)
            {
                return;
            }
            if (taken < minDetachment)
            {
                // Fewer healthy regulars than the configured minimum: not worth a patrol.
                MoveMembers(detached, garrison.MemberRoster, out _, out _);
                // Retried at every check while the garrison stays this small: say it when it changes.
                if (WarAiLog.IsNews("Patrol.abort:" + home.StringId, taken + "/" + minDetachment))
                {
                    WarAiLog.WriteEvent("Patrol", "dispatch aborted at " + home.Name + ": only " + taken + " healthy men, minimum " + minDetachment);
                }
                return;
            }

            MobileParty party = null;
            try
            {
                party = CustomPartyComponent.CreateCustomPartyWithTroopRoster(
                    home.GatePosition, 0.5f, home, MakeName(home), ownerClan,
                    detached, TroopRoster.CreateDummyTroopRoster(), home.Owner);
            }
            catch (Exception exception)
            {
                // The men were already taken out of the garrison: put them back before anything else.
                MoveMembers(detached, garrison.MemberRoster, out _, out _);
                WarAiLog.ErrorOnce("Patrol.DispatchCreate", exception);
                return;
            }
            if (party == null)
            {
                // Give the men back rather than losing them.
                MoveMembers(detached, garrison.MemberRoster, out _, out _);
                if (WarAiLog.IsNews("Patrol.fail:" + home.StringId, "null"))
                {
                    WarAiLog.WriteEvent("Patrol", "dispatch failed at " + home.Name + ": party creation returned null");
                }
                return;
            }

            // Registered right away: whatever fails below, the men stay tracked.
            Detachment d = new Detachment
            {
                Party = party,
                Home = home,
                StartHour = (float)CampaignTime.Now.ToHours,
                StartStrength = party.Party.EstimatedStrength,
            };
            _active[party.StringId] = d;

            try
            {
                // Short trips only (see MaxHours), so a few days of bread is enough to avoid starvation losses.
                ItemObject grain = DefaultItems.Grain;
                if (grain != null)
                {
                    party.ItemRoster.AddToCounts(grain, taken / 5 + 2);
                }

                party.SetMovePatrolAroundSettlement(home, MobileParty.NavigationType.Default, false);
            }
            catch (Exception exception)
            {
                // Undo: the next hourly tick merges the party straight back into the garrison.
                WarAiLog.ErrorOnce("Patrol.Dispatch", exception);
                d.Destination = home;
                d.Arrived = home;
                return;
            }
            // A dispatch that went through ends any earlier abort/failure notice for this fortress.
            WarAiLog.Forget("Patrol.abort:" + home.StringId);
            WarAiLog.Forget("Patrol.fail:" + home.StringId);
            if (WarAiLog.Diagnostics)
            {
                WarAiLog.Write("Patrol", "dispatched " + party.StringId + " from " + home.Name
                    + ": " + taken + " men, threat " + threat.ToString("0.00"));
                WarAiLog.Count(DayFeatures.Patrol, DayFeatures.Out);
                WarAiLog.Decided(DayFeatures.Patrol, true);
            }
            else if (WarAiLog.Summarizing)
            {
                WarAiLog.Digest.AddPatrolDispatched();
            }
        }

        /// <summary>
        /// Moves up to <paramref name="count"/> healthy regular troops (never heroes) from
        /// <paramref name="from"/> to <paramref name="to"/>, spread proportionally over the
        /// troop types, with their share of the XP. Wounded stay in the garrison to heal.
        /// </summary>
        private static int TakeHealthyRegulars(TroopRoster from, TroopRoster to, int count)
        {
            int healthyTotal = 0;
            for (int i = 0; i < from.Count; i++)
            {
                TroopRosterElement e = from.GetElementCopyAtIndex(i);
                if (!e.Character.IsHero)
                {
                    healthyTotal += e.Number - e.WoundedNumber;
                }
            }
            if (healthyTotal <= 0)
            {
                return 0;
            }
            count = Math.Min(count, healthyTotal);

            List<CharacterObject> characters = new List<CharacterObject>();
            List<int> takes = new List<int>();
            List<int> xps = new List<int>();
            List<int> healthy = new List<int>();
            int planned = 0;
            for (int i = 0; i < from.Count; i++)
            {
                TroopRosterElement e = from.GetElementCopyAtIndex(i);
                if (e.Character.IsHero || e.Number - e.WoundedNumber <= 0)
                {
                    continue;
                }
                int h = e.Number - e.WoundedNumber;
                int take = (int)Math.Floor((double)h * count / healthyTotal);
                characters.Add(e.Character);
                takes.Add(take);
                healthy.Add(h);
                xps.Add(e.Number > 0 ? (int)((long)e.Xp * take / e.Number) : 0);
                planned += take;
            }
            // Rounding remainder: one more man from the types that still have healthy ones left.
            for (int i = 0; i < characters.Count && planned < count; i++)
            {
                if (takes[i] < healthy[i])
                {
                    takes[i]++;
                    planned++;
                }
            }

            for (int i = 0; i < characters.Count; i++)
            {
                if (takes[i] <= 0)
                {
                    continue;
                }
                to.AddToCounts(characters[i], takes[i], false, 0, xps[i]);
                from.AddToCounts(characters[i], -takes[i], false, 0, -xps[i]);
            }
            return planned;
        }

        // --- Hourly: engage, evaluate ----------------------------------------------

        private void OnHourlyTick()
        {
            try
            {
                if (_active.Count == 0)
                {
                    return;
                }

                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                bool featureOn = settings != null && settings.EnableGuardPatrols;
                if (!featureOn)
                {
                    RecallEverything("FeatureOff");
                }

                foreach (Detachment d in new List<Detachment>(_active.Values))
                {
                    try
                    {
                        Tick(d, settings, featureOn);
                    }
                    catch (Exception exception)
                    {
                        WarAiLog.ErrorOnce("Patrol.Tick", exception);
                    }
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.OnHourlyTick", exception);
            }
        }

        /// <summary>
        /// One hour of one detachment. Merging and disbanding happen only here (never inside
        /// a vanilla event). With the feature off a detachment with a destination still walks
        /// home and merges; nothing new is engaged or dispatched.
        /// </summary>
        private void Tick(Detachment d, CoherentWarAISettings settings, bool featureOn)
        {
            if (!IsAlive(d))
            {
                _active.Remove(d.Party.StringId);
                return;
            }

            if (d.DisbandPending && TryDisband(d))
            {
                return;
            }

            if (!featureOn)
            {
                if (d.Destination != null)
                {
                    KeepGoingTo(d);
                }
                return;
            }

            if (d.Destination == null && Evaluate(d, settings))
            {
                if (d.DisbandPending)
                {
                    TryDisband(d);
                    return;
                }
            }

            if (d.Destination != null)
            {
                KeepGoingTo(d);
                return;
            }

            MobileParty party = d.Party;
            if (party.MapEvent != null || party.CurrentSettlement != null)
            {
                return;
            }

            Settlement center = PatrolCenter(d);
            if (center == null)
            {
                return;
            }
            MobilePartyAIModel aiModel = Campaign.Current?.Models?.MobilePartyAIModel;
            float radius = aiModel != null ? aiModel.GetSettlementNearbyThreatAndAllyCheckRadius(center, false) : 0f;

            if (party.DefaultBehavior == AiBehavior.EngageParty && party.TargetParty != null && party.TargetParty.IsActive)
            {
                if (IsEngageable(d, party.TargetParty, center, radius, out _))
                {
                    return;
                }
                if (WarAiLog.Diagnostics
                    && WarAiLog.IsNewDecision(DayFeatures.Patrol, "Patrol.engage:" + party.StringId, "dropped pursuit of " + party.TargetParty.StringId, null, out _))
                {
                    WarAiLog.Write("Patrol", "dropping pursuit of " + party.TargetParty.StringId + " from " + d.Home.Name);
                }
            }

            MobileParty target = FindWeakestHostile(d, center, radius);
            if (target != null)
            {
                party.SetMoveEngageParty(target, MobileParty.NavigationType.Default);
                // The order is re-issued every hour while the chase lasts: one line per new target,
                // the hours in between are only counted (and each target counts once as an engagement).
                if (WarAiLog.Diagnostics)
                {
                    if (WarAiLog.IsNewDecision(DayFeatures.Patrol, "Patrol.engage:" + party.StringId, "engage " + target.StringId, null, out _))
                    {
                        WarAiLog.Write("Patrol", "engaging " + target.StringId + " (" + target.Name + ") from " + d.Home.Name);
                        WarAiLog.Count(DayFeatures.Patrol, DayFeatures.Engagements);
                    }
                }
                else if (WarAiLog.Summarizing && WarAiLog.IsNews("Patrol.engage:" + party.StringId, target.StringId))
                {
                    WarAiLog.Digest.AddPatrolEngagement();
                }
            }
            else if (party.DefaultBehavior != AiBehavior.PatrolAroundPoint || party.TargetSettlement != center)
            {
                party.SetMovePatrolAroundSettlement(center, MobileParty.NavigationType.Default, false);
            }
        }

        /// <summary>The fortress to patrol around: home while it is ours, else the nearest own fortress (even besieged).</summary>
        private static Settlement PatrolCenter(Detachment d)
        {
            IFaction ours = d.Party.MapFaction;
            if (ours != null && d.Home.MapFaction == ours)
            {
                return d.Home;
            }
            return FindNearestOwnFortress(d.Party, null, true);
        }

        /// <summary>
        /// Asks the planner whether the patrol ends and ends it. Returns true when it did
        /// (destination set or disband pending), false when the party keeps patrolling.
        /// </summary>
        private bool Evaluate(Detachment d, CoherentWarAISettings settings)
        {
            if (d.Destination != null || d.DisbandPending)
            {
                return false;
            }

            Settlement home = d.Home;
            IFaction ours = d.Party.MapFaction;
            bool homeLost = ours == null || home.MapFaction != ours;
            bool homeBesieged = home.IsUnderSiege;
            bool hasOther = ours != null && FindNearestOwnFortress(d.Party, home) != null;
            bool ownsAny = OwnsAnyFortress(ours);
            float threat = homeLost ? 0f : CoherentGarrisonModel.EstimateActiveThreat(home, settings, null);
            float elapsed = (float)CampaignTime.Now.ToHours - d.StartHour;

            GuardPatrolDecision decision = GuardPatrolPlanner.Evaluate(elapsed, threat,
                (int)d.Party.Party.EstimatedStrength, (int)d.StartStrength, homeBesieged, homeLost,
                hasOther, settings.PatrolMaxHours, realmOwnsAnyFortress: ownsAny);
            if (decision.Destination == GuardPatrolDestination.None)
            {
                return false;
            }

            return EndPatrol(d, decision.Reason.ToString(), decision.Destination);
        }

        /// <summary>
        /// Ends the patrol. Only marks (destination or disband); the party is never destroyed
        /// or merged here, so this is safe inside vanilla events. Returns false when no own
        /// fortress is reachable right now but the realm still owns some (all besieged): the
        /// party stays out and is re-checked hourly.
        /// </summary>
        private bool EndPatrol(Detachment d, string reason, GuardPatrolDestination destination)
        {
            IFaction ours = d.Party.MapFaction;
            Settlement target = null;
            if (destination == GuardPatrolDestination.Home)
            {
                target = ours != null && d.Home.MapFaction == ours && !d.Home.IsUnderSiege
                    ? d.Home
                    : FindNearestOwnFortress(d.Party, d.Home);
            }
            else if (destination == GuardPatrolDestination.NearestOwnFortress)
            {
                target = FindNearestOwnFortress(d.Party, d.Home);
            }

            if (target == null)
            {
                if (destination != GuardPatrolDestination.Disband && OwnsAnyFortress(ours))
                {
                    if (!d.StayingOut)
                    {
                        d.StayingOut = true;
                        WarAiLog.WriteEvent("Patrol", "ending " + d.Party.StringId + " (" + reason + "): no own fortress reachable, staying out");
                    }
                    return false;
                }
                if (WarAiLog.IsNews("Patrol.disband:" + d.Party.StringId, "pending"))
                {
                    WarAiLog.WriteEvent("Patrol", "ending " + d.Party.StringId + " (" + reason + "): realm owns no fortress, disband pending");
                }
                d.DisbandPending = true;
                return true;
            }

            d.StayingOut = false;
            d.Destination = target;
            d.Arrived = null;
            if (WarAiLog.Diagnostics)
            {
                WarAiLog.Write("Patrol", "ending " + d.Party.StringId + " (" + reason + "), going to " + target.Name);
                WarAiLog.Count(DayFeatures.Patrol, DayFeatures.Ended);
                WarAiLog.Decided(DayFeatures.Patrol, true);
            }
            else if (WarAiLog.Summarizing)
            {
                WarAiLog.Digest.AddPatrolEnded(reason);
            }
            if (d.Party.CurrentSettlement != target)
            {
                d.Party.SetMoveGoToSettlement(target, MobileParty.NavigationType.Default, false);
            }
            return true;
        }

        /// <summary>Dissolves a party whose realm owns no fortress. False (flag cleared) when it owns one again.</summary>
        /// <remarks>
        /// Disband only happens when the realm owns no fortress at all (there is nowhere to merge to);
        /// a realm that merely lost the home fortress retargets in KeepGoingTo instead.
        /// </remarks>
        private bool TryDisband(Detachment d)
        {
            if (OwnsAnyFortress(d.Party.MapFaction))
            {
                d.DisbandPending = false;
                return false;
            }
            if (d.Party.MapEvent != null)
            {
                // Never destroy a party in a battle; DisbandPending stays set, retried next hour.
                return false;
            }
            WarAiLog.WriteEvent("Patrol", "disbanded " + d.Party.StringId + " (realm owns no fortress)");
            _active.Remove(d.Party.StringId);
            DestroyPartyAction.Apply(null, d.Party);
            return true;
        }

        /// <summary>Re-issues the walk home when the AI drifted, retargets when the destination became unusable, merges on arrival.</summary>
        private void KeepGoingTo(Detachment d)
        {
            IFaction ours = d.Party.MapFaction;
            Settlement target = d.Destination;
            bool arrived = d.Party.CurrentSettlement == target || d.Arrived == target;
            if (ours != null && target.MapFaction == ours && arrived)
            {
                Merge(d, target);
                return;
            }

            if (ours == null || target.MapFaction != ours || target.IsUnderSiege)
            {
                Settlement alternative = ours == null ? null : FindNearestOwnFortress(d.Party, null);
                if (alternative == null)
                {
                    d.Destination = null;
                    d.Arrived = null;
                    if (OwnsAnyFortress(ours))
                    {
                        // All own fortresses besieged: stay out and patrol, re-check next hour.
                        if (!d.StayingOut)
                        {
                            d.StayingOut = true;
                            WarAiLog.WriteEvent("Patrol", d.Party.StringId + ": destination lost, no own fortress reachable, staying out");
                        }
                        Settlement center = PatrolCenter(d);
                        if (center != null && d.Party.MapEvent == null)
                        {
                            d.Party.SetMovePatrolAroundSettlement(center, MobileParty.NavigationType.Default, false);
                        }
                    }
                    else
                    {
                        d.DisbandPending = true;
                        TryDisband(d);
                    }
                    return;
                }
                target = alternative;
                d.Destination = target;
                d.Arrived = null;
                d.StayingOut = false;
            }

            if (d.Party.CurrentSettlement == target)
            {
                Merge(d, target);
            }
            else if (d.Party.MapEvent == null && d.Party.TargetSettlement != target)
            {
                d.Party.SetMoveGoToSettlement(target, MobileParty.NavigationType.Default, false);
            }
        }

        private static bool IsAlive(Detachment d)
        {
            return d.Party != null && d.Party.IsActive && d.Home != null;
        }

        private static bool OwnsAnyFortress(IFaction faction)
        {
            if (faction == null)
            {
                return false;
            }
            foreach (Settlement settlement in faction.Settlements)
            {
                if (settlement.IsFortification && settlement.Town != null && settlement.MapFaction == faction)
                {
                    return true;
                }
            }
            return false;
        }

        private static Settlement FindNearestOwnFortress(MobileParty party, Settlement exclude, bool allowBesieged = false)
        {
            IFaction faction = party.MapFaction;
            if (faction == null)
            {
                return null;
            }
            Vec2 here = party.Position.ToVec2();
            Settlement best = null;
            float bestDistance = float.MaxValue;
            foreach (Settlement settlement in faction.Settlements)
            {
                if (settlement == exclude || !settlement.IsFortification || settlement.Town == null
                    || (!allowBesieged && settlement.IsUnderSiege) || settlement.MapFaction != faction)
                {
                    continue;
                }
                float distance = here.Distance(settlement.GatePosition.ToVec2());
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = settlement;
                }
            }
            return best;
        }

        /// <summary>Whether <paramref name="other"/> is a hostile land party inside the patrol radius that we clearly outmatch.</summary>
        private bool IsEngageable(Detachment d, MobileParty other, Settlement center, float radius, out float strength)
        {
            strength = 0f;
            IFaction ours = d.Party.MapFaction;
            if (ours == null || radius <= 0f || !other.IsActive || other == d.Party || other.IsGarrison || other.IsMilitia
                || other.Party == null || other.IsCurrentlyAtSea || other.CurrentSettlement != null || other.MapEvent != null
                || other.MapFaction == null || other.AttachedTo != null || other.IsDisbanding
                || !FactionManager.IsAtWarAgainstFaction(other.MapFaction, ours))
            {
                return false;
            }
            if (other.Position.Distance(center.GatePosition.ToVec2()) > radius)
            {
                return false;
            }

            Army army = other.Army;
            strength = army != null && army.LeaderParty == other ? army.EstimatedStrength : other.Party.EstimatedStrength;
            return strength > 0f && strength * EngageSuperiority <= d.Party.Party.EstimatedStrength;
        }

        /// <summary>Weakest hostile land party around the patrol centre that we clearly outmatch.</summary>
        private MobileParty FindWeakestHostile(Detachment d, Settlement center, float radius)
        {
            if (radius <= 0f || d.Party.MapFaction == null)
            {
                return null;
            }

            MobileParty best = null;
            float bestStrength = float.MaxValue;

            LocatableSearchData<MobileParty> data = MobileParty.StartFindingLocatablesAroundPosition(center.GatePosition.ToVec2(), radius);
            for (MobileParty other = MobileParty.FindNextLocatable(ref data); other != null; other = MobileParty.FindNextLocatable(ref data))
            {
                if (IsEngageable(d, other, center, radius, out float strength) && strength < bestStrength)
                {
                    bestStrength = strength;
                    best = other;
                }
            }
            return best;
        }

        // --- Entering a fortress: mark, merge in the hourly tick --------------------

        private void OnSettlementEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            try
            {
                if (party == null || settlement == null || !_active.TryGetValue(party.StringId, out Detachment d))
                {
                    return;
                }
                if (d.Destination == settlement)
                {
                    d.Arrived = settlement;
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.OnSettlementEntered", exception);
            }
        }

        private void Merge(Detachment d, Settlement fortress)
        {
            if (fortress.Town == null)
            {
                return;
            }

            MobileParty garrison = fortress.Town.GarrisonParty;
            if (garrison == null)
            {
                fortress.AddGarrisonParty();
                garrison = fortress.Town.GarrisonParty;
            }
            if (garrison == null)
            {
                // Keep the men alive and try again next hour rather than destroying them.
                if (WarAiLog.IsNews("Patrol.postponed:" + fortress.StringId, "no garrison"))
                {
                    WarAiLog.WriteEvent("Patrol", "merge into " + fortress.Name + " postponed: no garrison party");
                }
                return;
            }
            WarAiLog.Forget("Patrol.postponed:" + fortress.StringId);

            MobileParty party = d.Party;
            if (party.MapEvent != null || garrison.MapEvent != null)
            {
                // Rosters are in use by a battle; retry next hour.
                return;
            }
            MergeRecord record = new MergeRecord
            {
                GarrisonMenBefore = garrison.MemberRoster.TotalManCount,
                GarrisonXpBefore = XpSum(garrison.MemberRoster),
                DungeonPrisonersBefore = fortress.Party.PrisonRoster.TotalManCount,
            };

            MoveMembers(party.MemberRoster, garrison.MemberRoster, out int men, out int xp);
            record.MenMerged = men;
            record.XpMerged = xp;

            // Prisoners go to the fortress dungeon (the settlement party's prison roster, where vanilla
            // keeps prisoners), not to the garrison party. Usually none are left: on entering a friendly
            // fortress vanilla already sells a party's regular prisoners and hands over hero prisoners
            // (PartiesSellPrisonerCampaignBehavior.OnSettlementEntered). Hero prisoners move through the
            // vanilla action; destroying a party that still holds them would release them.
            List<TroopRosterElement> prisoners = new List<TroopRosterElement>();
            for (int i = 0; i < party.PrisonRoster.Count; i++)
            {
                prisoners.Add(party.PrisonRoster.GetElementCopyAtIndex(i));
            }
            foreach (TroopRosterElement e in prisoners)
            {
                if (e.Character.IsHero)
                {
                    TransferPrisonerAction.Apply(e.Character, party.Party, fortress.Party);
                }
                else
                {
                    fortress.Party.PrisonRoster.AddToCounts(e.Character, e.Number, false, e.WoundedNumber, e.Xp);
                    party.PrisonRoster.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber, -e.Xp);
                }
                record.PrisonersMoved += e.Number;
            }

            record.GarrisonMenAfter = garrison.MemberRoster.TotalManCount;
            record.GarrisonXpAfter = XpSum(garrison.MemberRoster);
            record.DungeonPrisonersAfter = fortress.Party.PrisonRoster.TotalManCount;
            record.PatrolMembersLeft = party.MemberRoster.TotalManCount;
            record.PatrolPrisonersLeft = party.PrisonRoster.TotalManCount;
            if (_recordMergesForTest)
            {
                LastMerges[fortress.StringId] = record;
            }

            if (record.PatrolMembersLeft > 0 || record.PatrolPrisonersLeft > 0)
            {
                // Never destroy a party that still holds people - unless 24 hourly retries could not move
                // them. Then the party is removed after all: an untracked leaderless party would stay on
                // the map for good, and vanilla releases whatever prisoners are still left in it.
                if (++d.MergeAttempts >= MaxMergeAttempts)
                {
                    WarAiLog.ErrorOnce("Patrol.MergeIncomplete", new InvalidOperationException(
                        "merge into " + fortress.StringId + " cannot empty the rosters after " + MaxMergeAttempts + " attempts"));
                    WarAiLog.WriteEvent("Patrol", "merge into " + fortress.Name + " given up: " + record.PatrolMembersLeft
                        + " men, " + record.PatrolPrisonersLeft + " prisoners left, party removed");
                    _active.Remove(party.StringId);
                    DestroyPartyAction.Apply(null, party);
                    return;
                }
                // Retried hourly for the same party: say it when what is left changes.
                if (WarAiLog.IsNews("Patrol.incomplete:" + party.StringId,
                    record.PatrolMembersLeft + "/" + record.PatrolPrisonersLeft))
                {
                    WarAiLog.WriteEvent("Patrol", "merge into " + fortress.Name + " incomplete: " + record.PatrolMembersLeft
                        + " men, " + record.PatrolPrisonersLeft + " prisoners left, party kept");
                }
                return;
            }

            _active.Remove(party.StringId);
            DestroyPartyAction.Apply(null, party);
            WarAiLog.Forget("Patrol.incomplete:" + party.StringId);
            if (WarAiLog.Diagnostics)
            {
                WarAiLog.Write("Patrol", "merged into " + fortress.Name + ": " + men + " men back, "
                    + record.PrisonersMoved + " prisoners");
                WarAiLog.Count(DayFeatures.Patrol, DayFeatures.Merged);
                WarAiLog.Count(DayFeatures.Patrol, DayFeatures.MenBack, men);
                WarAiLog.Decided(DayFeatures.Patrol, true);
            }
            else if (WarAiLog.Summarizing)
            {
                WarAiLog.Digest.AddPatrolMerged(men);
            }
        }

        /// <summary>Moves every member (with wounded and XP) from one roster to the other.</summary>
        private static void MoveMembers(TroopRoster from, TroopRoster to, out int men, out int xp)
        {
            men = 0;
            xp = 0;
            List<TroopRosterElement> elements = new List<TroopRosterElement>();
            for (int i = 0; i < from.Count; i++)
            {
                elements.Add(from.GetElementCopyAtIndex(i));
            }
            foreach (TroopRosterElement e in elements)
            {
                to.AddToCounts(e.Character, e.Number, false, e.WoundedNumber, e.Xp);
                from.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber, -e.Xp);
                men += e.Number;
                xp += e.Xp;
            }
        }

        private static int XpSum(TroopRoster roster)
        {
            int sum = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                sum += roster.GetElementCopyAtIndex(i).Xp;
            }
            return sum;
        }

        // --- Reactions (mark only; the hourly tick acts) ----------------------------

        private void OnSiegeStarted(SiegeEvent siege)
        {
            try
            {
                Settlement besieged = siege?.BesiegedSettlement;
                if (besieged != null)
                {
                    ReevaluateHome(besieged);
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.OnSiegeStarted", exception);
            }
        }

        private void OnSettlementOwnerChanged(Settlement settlement, bool openToClaim, Hero newOwner, Hero oldOwner,
            Hero capturerHero, ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail detail)
        {
            try
            {
                ReevaluateHome(settlement);
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.OnSettlementOwnerChanged", exception);
            }
        }

        private void ReevaluateHome(Settlement home)
        {
            if (_active.Count == 0 || CoherentWarAISettings.Current == null)
            {
                return;
            }
            foreach (Detachment d in new List<Detachment>(_active.Values))
            {
                if (d.Home == home && IsAlive(d))
                {
                    Evaluate(d, CoherentWarAISettings.Current);
                }
            }
        }

        private void OnPartyDestroyed(MobileParty party, PartyBase destroyer)
        {
            try
            {
                if (party != null)
                {
                    if (_active.Remove(party.StringId))
                    {
                        WarAiLog.Forget("Patrol.engage:" + party.StringId);
                        WarAiLog.Forget("Patrol.disband:" + party.StringId);
                        WarAiLog.Forget("Patrol.incomplete:" + party.StringId);
                    }
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("Patrol.OnPartyDestroyed", exception);
            }
        }

        private void RecallEverything(string reason)
        {
            foreach (Detachment d in new List<Detachment>(_active.Values))
            {
                if (!IsAlive(d))
                {
                    _active.Remove(d.Party.StringId);
                    continue;
                }
                if (d.Destination == null && !d.DisbandPending)
                {
                    EndPatrol(d, reason, GuardPatrolDestination.Home);
                }
            }
        }
    }
}
