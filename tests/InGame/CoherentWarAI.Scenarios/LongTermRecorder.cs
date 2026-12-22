using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CoherentWarAI.Logic;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// Raw-event recorder of the long-term runs (T-0632). Read-only: it never changes game state.
    /// Every line is "lt1 &lt;kind&gt; key=value ..." (format in tests/InGame/README.md) written through the
    /// harness context's Log. Every listener catches its own exceptions (<see cref="Guard"/>), counts
    /// them and the scenario reports the count in a check at the end. This part holds the map, owner
    /// changes, sieges, battles, wars and the monthly summaries; armies, threat episodes, lord
    /// whereabouts and the drill economy are in LongTermRecorder.Armies.cs, party recovery after lost
    /// battles in LongTermRecorder.Recovery.cs.
    /// </summary>
    internal sealed partial class LongTermRecorder
    {
        public const int MonthDays = 21;
        public const float GoldFloor = 8000f;
        // Map units a lord party covers in one hour / one day; only used to bucket distances ("travel days").
        public const float UnitsPerHour = 4.5f;
        public const float UnitsPerDay = UnitsPerHour * 24f;
        private const float BattleMinMen = 100f;

        private readonly Action<string> _log;
        private double _t0Days;
        private bool _started;

        public int ExceptionCount { get; private set; }

        public string FirstException { get; private set; }

        public int DailyTicks { get; private set; }

        public int FortCount
        {
            get { return _forts.Count; }
        }

        public LongTermRecorder(Action<string> log)
        {
            _log = log;
        }

        // ---- line builder ------------------------------------------------------------------------------

        private sealed class Ln
        {
            private readonly StringBuilder _sb = new StringBuilder("lt1 ", 160);

            public Ln(string kind)
            {
                _sb.Append(kind);
            }

            public Ln S(string key, string value)
            {
                _sb.Append(' ').Append(key).Append('=');
                if (string.IsNullOrEmpty(value))
                {
                    _sb.Append('-');
                    return this;
                }

                foreach (char c in value)
                {
                    _sb.Append(c == ' ' || c == '\n' || c == '\r' || c == '\t' ? '_' : c);
                }

                return this;
            }

            public Ln I(string key, long value)
            {
                _sb.Append(' ').Append(key).Append('=').Append(value.ToString(CultureInfo.InvariantCulture));
                return this;
            }

            public Ln F(string key, double value, string format = "F2")
            {
                _sb.Append(' ').Append(key).Append('=').Append(value.ToString(format, CultureInfo.InvariantCulture));
                return this;
            }

            public Ln B(string key, bool value)
            {
                _sb.Append(' ').Append(key).Append('=').Append(value ? '1' : '0');
                return this;
            }

            public override string ToString()
            {
                return _sb.ToString();
            }
        }

        private void Emit(Ln line)
        {
            _log(line.ToString());
        }

        private void Guard(string where, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ExceptionCount++;
                if (FirstException == null)
                {
                    FirstException = where + ": " + ex.GetType().Name + ": " + ex.Message;
                }
            }
        }

        // ---- small helpers -----------------------------------------------------------------------------

        private double DayNow()
        {
            return CampaignTime.Now.ToDays - _t0Days;
        }

        private static double HoursNow()
        {
            return CampaignTime.Now.ToHours;
        }

        private static string Id(MBObjectBase o)
        {
            return o == null ? "-" : o.StringId;
        }

        private static string FactionId(IFaction f)
        {
            return f == null ? "-" : f.StringId;
        }

        /// <summary>Kingdom of a clan, else the clan itself (minor faction), else null.</summary>
        private static IFaction FactionOf(Clan clan)
        {
            if (clan == null)
            {
                return null;
            }

            return (IFaction)clan.Kingdom ?? clan;
        }

        private static float Dist(CampaignVec2 a, CampaignVec2 b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static int Men(MobileParty party)
        {
            return party == null || party.MemberRoster == null ? 0 : party.MemberRoster.TotalManCount;
        }

        private static int Men(PartyBase party)
        {
            return party == null || party.MemberRoster == null ? 0 : party.MemberRoster.TotalManCount;
        }

        private static double Median(List<double> values)
        {
            if (values.Count == 0)
            {
                return 0;
            }

            values.Sort();
            int mid = values.Count / 2;
            return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2.0;
        }

        private static bool IsFort(Settlement s)
        {
            return s != null && s.IsFortification && s.Town != null;
        }

        // Defenders inside a fief: garrison party, militia and lord parties present.
        private struct Inside
        {
            public int Garrison;
            public int Militia;
            public int LordParties;
            public int LordMen;

            public int Total
            {
                get { return Garrison + Militia + LordMen; }
            }
        }

        private static Inside DefendersOf(Settlement s)
        {
            var d = new Inside();
            d.Garrison = Men(s.Town?.GarrisonParty);
            d.Militia = (int)s.Militia;
            foreach (MobileParty p in s.Parties)
            {
                if (p != null && p.IsLordParty && p.IsActive)
                {
                    d.LordParties++;
                    d.LordMen += Men(p);
                }
            }

            return d;
        }

        /// <summary>What a hero is doing, from vanilla facts only.</summary>
        private static string ActivityOf(Hero h, Settlement fief)
        {
            if (h == null)
            {
                return "none";
            }

            if (!h.IsAlive)
            {
                return "dead";
            }

            if (h.IsPrisoner)
            {
                return "prisoner";
            }

            MobileParty p = h.PartyBelongedTo;
            if (p == null)
            {
                return "noparty";
            }

            if (fief != null && p.CurrentSettlement == fief)
            {
                return "inside";
            }

            if (p.BesiegerCamp != null)
            {
                return "siege";
            }

            if (p.MapEvent != null)
            {
                return "battle";
            }

            if (p.Army != null)
            {
                return "army";
            }

            switch (p.DefaultBehavior)
            {
                case AiBehavior.DefendSettlement:
                    return "defending";
                case AiBehavior.BesiegeSettlement:
                case AiBehavior.AssaultSettlement:
                case AiBehavior.RaidSettlement:
                    return "attacking";
                default:
                    return "wandering";
            }
        }

        private static float DistOf(Hero h, Settlement fief)
        {
            MobileParty p = h == null ? null : h.PartyBelongedTo;
            return p == null || fief == null ? -1f : Dist(p.Position, fief.GatePosition);
        }

        // ---- fortifications, class, gateway ------------------------------------------------------------

        private readonly List<Settlement> _forts = new List<Settlement>();
        private readonly Dictionary<Settlement, int> _fortIndex = new Dictionary<Settlement, int>();
        private IList<int>[] _adjacency;
        private float[] _gate;
        private string[] _class0;
        private readonly float _gatewaySaturation = new CoherentWarAISettings().GatewaySaturation;

        private void BuildFortifications()
        {
            foreach (Settlement s in Settlement.All)
            {
                if (IsFort(s))
                {
                    _fortIndex[s] = _forts.Count;
                    _forts.Add(s);
                }
            }

            _adjacency = new IList<int>[_forts.Count];
            for (int i = 0; i < _forts.Count; i++)
            {
                var list = new List<int>();
                foreach (Settlement n in _forts[i].Town.GetNeighborFortifications(MobileParty.NavigationType.All))
                {
                    int j;
                    if (n != null && _fortIndex.TryGetValue(n, out j))
                    {
                        list.Add(j);
                    }
                }

                _adjacency[i] = list;
            }

            _gate = new float[_forts.Count];
            _class0 = new string[_forts.Count];
        }

        /// <summary>
        /// Same algorithm as the mod's ChokepointMapBehavior.Recompute (ChokepointAnalyzer on the neighbour
        /// graph of the fortifications, once per faction, our = the faction's map, foreign = the rest),
        /// computed here because the mod computes nothing with its switches off.
        /// </summary>
        private void ComputeGateways()
        {
            var factions = new HashSet<IFaction>();
            foreach (Settlement s in _forts)
            {
                if (s.MapFaction != null)
                {
                    factions.Add(s.MapFaction);
                }
            }

            var scores = new float[_forts.Count];
            foreach (IFaction faction in factions)
            {
                var isOurs = new bool[_forts.Count];
                var isForeign = new bool[_forts.Count];
                for (int i = 0; i < _forts.Count; i++)
                {
                    if (_forts[i].MapFaction == faction)
                    {
                        isOurs[i] = true;
                    }
                    else
                    {
                        isForeign[i] = true;
                    }
                }

                float[] weights = ChokepointAnalyzer.ComputeGatewayWeights(_adjacency, isOurs, isForeign);
                for (int i = 0; i < _forts.Count; i++)
                {
                    if (isOurs[i] && weights[i] > 1f)
                    {
                        scores[i] = ChokepointAnalyzer.NormalizeGatewayWeight(weights[i], _gatewaySaturation);
                    }
                }
            }

            _gate = scores;
        }

        /// <summary>core when every neighbouring fortification belongs to faction f, else frontier.</summary>
        private string ClassFor(int index, IFaction f)
        {
            foreach (int j in _adjacency[index])
            {
                if (_forts[j].MapFaction != f)
                {
                    return "frontier";
                }
            }

            return "core";
        }

        private int NearestFort(CampaignVec2 position, out float distance)
        {
            int best = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < _forts.Count; i++)
            {
                float d = Dist(position, _forts[i].GatePosition);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = i;
                }
            }

            distance = best < 0 ? -1f : bestDist;
            return best;
        }

        // ---- start / stop ------------------------------------------------------------------------------

        private int _ownerChanges;
        private int _siegesStarted;
        private int _siegesCaptured;
        private int _siegesLifted;
        private int _battles;
        private int _armiesCreated;
        private int _armiesGone;
        private readonly Dictionary<Settlement, int> _flips = new Dictionary<Settlement, int>();

        public void Start()
        {
            _started = true;
            _t0Days = CampaignTime.Now.ToDays;
            BuildFortifications();
            ComputeGateways();

            foreach (Settlement s in _forts)
            {
                int i = _fortIndex[s];
                _class0[i] = ClassFor(i, s.MapFaction);
                Emit(new Ln("map").I("day", 0).S("fief", s.StringId).S("type", s.IsTown ? "town" : "castle")
                    .S("kingdom", FactionId(s.MapFaction)).S("class", _class0[i]).F("gate", _gate[i]));
            }

            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () => Guard("daily", OnDaily));
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, () => Guard("hourly", OnHourly));
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this,
                (settlement, openToClaim, newOwner, oldOwner, capturer, detail) =>
                    Guard("owner", () => OnOwnerChanged(settlement, newOwner, oldOwner, detail)));
            CampaignEvents.OnSiegeEventStartedEvent.AddNonSerializedListener(this,
                siege => Guard("siege-start", () => OnSiegeStarted(siege)));
            CampaignEvents.OnSiegeEventEndedEvent.AddNonSerializedListener(this,
                siege => Guard("siege-end", () => OnSiegeEnded(siege)));
            CampaignEvents.MapEventStarted.AddNonSerializedListener(this, (mapEvent, attacker, defender) =>
            {
                Guard("map-event-start", () => OnMapEventStarted(mapEvent, attacker, defender));
                Guard("party-snapshot", () => SnapshotMapEvent(mapEvent));
            });
            CampaignEvents.OnPartyAddedToMapEventEvent.AddNonSerializedListener(this,
                party => Guard("party-join", () => SnapshotParty(party?.MapEvent, party)));
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, mapEvent =>
            {
                Guard("battle", () => OnMapEventEnded(mapEvent));
                Guard("party-loss", () => OnPartyLosses(mapEvent));
            });
            CampaignEvents.ArmyCreated.AddNonSerializedListener(this,
                army => Guard("army-created", () => OnArmyCreated(army)));
            CampaignEvents.ArmyDispersed.AddNonSerializedListener(this,
                (army, reason, isPlayers) => Guard("army-gone", () => OnArmyDispersed(army, reason)));
            CampaignEvents.WarDeclared.AddNonSerializedListener(this,
                (a, b, detail) => Guard("war", () => OnDiplomacy("war", a, b, detail.ToString())));
            CampaignEvents.MakePeace.AddNonSerializedListener(this,
                (a, b, detail) => Guard("peace", () => OnDiplomacy("peace", a, b, detail.ToString())));

            Guard("start-armies", ScanExistingArmies);
        }

        public void Stop()
        {
            CampaignEvents.DailyTickEvent.ClearListeners(this);
            CampaignEvents.HourlyTickEvent.ClearListeners(this);
            CampaignEvents.OnSettlementOwnerChangedEvent.ClearListeners(this);
            CampaignEvents.OnSiegeEventStartedEvent.ClearListeners(this);
            CampaignEvents.OnSiegeEventEndedEvent.ClearListeners(this);
            CampaignEvents.MapEventStarted.ClearListeners(this);
            CampaignEvents.MapEventEnded.ClearListeners(this);
            CampaignEvents.OnPartyAddedToMapEventEvent.ClearListeners(this);
            CampaignEvents.ArmyCreated.ClearListeners(this);
            CampaignEvents.ArmyDispersed.ClearListeners(this);
            CampaignEvents.WarDeclared.ClearListeners(this);
            CampaignEvents.MakePeace.ClearListeners(this);
            Guard("finish-recovery", FlushRecovery);
            Guard("finish", () =>
            {
                if (_started)
                {
                    FinishEndedSieges(true);
                    FlushArmyPasses();
                    WriteTotal(true);
                }
            });
        }

        // ---- owner changes -----------------------------------------------------------------------------

        private void OnOwnerChanged(Settlement settlement, Hero newOwner, Hero oldOwner, ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail detail)
        {
            int i;
            if (!_fortIndex.TryGetValue(settlement, out i))
            {
                return;
            }

            Clan oldClan = oldOwner == null ? null : oldOwner.Clan;
            Clan newClan = newOwner == null ? null : newOwner.Clan;
            IFaction oldFaction = FactionOf(oldClan);
            if (oldFaction != FactionOf(newClan))
            {
                // An award inside the kingdom is logged below but is no change of kingdom.
                _ownerChanges++;
                int count;
                _flips.TryGetValue(settlement, out count);
                _flips[settlement] = count + 1;
            }

            SiegeRec rec;
            if (_sieges.TryGetValue(settlement, out rec))
            {
                rec.OwnerChanged = true;
            }

            if (_ended.TryGetValue(settlement, out rec) && newClan != null && FactionOf(newClan) == rec.Besieger)
            {
                FinishSiege(rec, true);
            }

            Emit(new Ln("owner").F("day", DayNow()).S("fief", settlement.StringId)
                .S("from", FactionId(oldFaction)).S("from_clan", Id(oldClan))
                .S("to", FactionId(FactionOf(newClan))).S("to_clan", Id(newClan))
                .S("detail", detail.ToString()).S("class0", _class0[i])
                .S("class_loser", oldFaction == null ? "-" : ClassFor(i, oldFaction))
                .F("gate", _gate[i]).F("owner_dist", DistOf(oldOwner, settlement), "F0")
                .S("owner_act", ActivityOf(oldOwner, settlement)));
        }

        // ---- sieges ------------------------------------------------------------------------------------

        private sealed class SiegeRec
        {
            public Settlement Fief;
            public IFaction Besieger;
            public double StartDay;
            public bool Relief;
            public bool OwnerChanged;
            public double EndDay;
            public double EndH;
        }

        private readonly Dictionary<Settlement, SiegeRec> _sieges = new Dictionary<Settlement, SiegeRec>();

        // Ended sieges waiting for their outcome: the game raises the siege-ended event before it hands the
        // fief over, so "lifted" is only certain once no owner change followed.
        private readonly Dictionary<Settlement, SiegeRec> _ended = new Dictionary<Settlement, SiegeRec>();

        private void OnSiegeStarted(SiegeEvent siege)
        {
            Settlement s = siege == null ? null : siege.BesiegedSettlement;
            if (s == null || !IsFort(s))
            {
                return;
            }

            int men = 0;
            int parties = 0;
            foreach (PartyBase p in siege.BesiegerCamp.GetInvolvedPartiesForEventType())
            {
                men += Men(p);
                parties++;
            }

            IFaction besieger = siege.BesiegerCamp.LeaderParty == null ? null : siege.BesiegerCamp.LeaderParty.MapFaction;
            SiegeRec previous;
            if (_ended.TryGetValue(s, out previous))
            {
                FinishSiege(previous, false);
            }

            var rec = new SiegeRec { Fief = s, Besieger = besieger, StartDay = DayNow() };
            _sieges[s] = rec;
            _siegesStarted++;

            Inside d = DefendersOf(s);
            Hero owner = s.OwnerClan == null ? null : s.OwnerClan.Leader;
            Emit(new Ln("siege-start").F("day", DayNow()).S("fief", s.StringId).S("owner_clan", Id(s.OwnerClan))
                .S("kingdom", FactionId(s.MapFaction)).S("besieger", FactionId(besieger))
                .I("men", men).I("parties", parties).I("def_garrison", d.Garrison).I("def_militia", d.Militia)
                .I("def_lords", d.LordParties).I("def_lord_men", d.LordMen)
                .F("owner_dist", DistOf(owner, s), "F0").S("owner_act", ActivityOf(owner, s)));
            OnSiegeStartedThreat(siege, s, d, men);
        }

        private void OnSiegeEnded(SiegeEvent siege)
        {
            Settlement s = siege == null ? null : siege.BesiegedSettlement;
            SiegeRec rec;
            if (s == null || !_sieges.TryGetValue(s, out rec))
            {
                return;
            }

            _sieges.Remove(s);
            rec.EndDay = DayNow();
            rec.EndH = HoursNow();
            _ended[s] = rec;
            if (rec.OwnerChanged || (rec.Besieger != null && s.MapFaction == rec.Besieger))
            {
                FinishSiege(rec, true);
            }
        }

        private void FinishEndedSieges(bool all)
        {
            if (_ended.Count == 0)
            {
                return;
            }

            double nowH = HoursNow();
            foreach (SiegeRec rec in new List<SiegeRec>(_ended.Values))
            {
                if (all || nowH - rec.EndH >= 1.0)
                {
                    FinishSiege(rec, rec.Besieger != null && rec.Fief.MapFaction == rec.Besieger);
                }
            }
        }

        /// <summary>Writes the outcome of an ended siege, with the time at which it ended.</summary>
        private void FinishSiege(SiegeRec rec, bool captured)
        {
            Settlement s = rec.Fief;
            _ended.Remove(s);
            if (captured)
            {
                _siegesCaptured++;
            }
            else
            {
                _siegesLifted++;
            }

            Emit(new Ln("siege-end").F("day", rec.EndDay).S("fief", s.StringId).S("reason", captured ? "captured" : "lifted")
                .F("duration", rec.EndDay - rec.StartDay).B("relieved", rec.Relief));
            OnSiegeEndedThreat(s, captured, rec.EndDay, rec.EndH);
        }

        private void MarkRelief(SiegeRec rec, string how, MobileParty by)
        {
            if (rec.Relief)
            {
                return;
            }

            rec.Relief = true;
            Emit(new Ln("siege-relief").F("day", DayNow()).S("fief", rec.Fief.StringId).S("how", how)
                .S("by", by == null || by.LeaderHero == null ? "-" : by.LeaderHero.StringId)
                .F("after", DayNow() - rec.StartDay));
        }

        // Hourly: the first own-side field force heading for / arriving at a besieged fief is the relief.
        private void CheckReliefHourly()
        {
            if (_sieges.Count == 0)
            {
                return;
            }

            foreach (SiegeRec rec in new List<SiegeRec>(_sieges.Values))
            {
                if (rec.Relief)
                {
                    continue;
                }

                Kingdom k = rec.Fief.MapFaction as Kingdom;
                if (k == null)
                {
                    continue;
                }

                foreach (MobileParty p in k.AllParties)
                {
                    if (p == null || !p.IsLordParty || !p.IsActive || p.IsMainParty || p.CurrentSettlement == rec.Fief)
                    {
                        continue;
                    }

                    if (TargetsFief(p, rec.Fief) && Dist(p.Position, rec.Fief.GatePosition) < 6f * UnitsPerHour)
                    {
                        MarkRelief(rec, "field-force", p);
                        break;
                    }
                }
            }
        }

        private static bool TargetsFief(MobileParty p, Settlement fief)
        {
            if (p.Army != null && p.Army.AiBehaviorObject == fief)
            {
                return true;
            }

            return p.TargetSettlement == fief || p.ShortTermTargetSettlement == fief;
        }

        // ---- map events --------------------------------------------------------------------------------

        private void OnMapEventStarted(MapEvent mapEvent, PartyBase attacker, PartyBase defender)
        {
            MarkArmyParticipation(attacker);
            MarkArmyParticipation(defender);
            Guard("army-pass-battle", () => MarkPassBattle(mapEvent, attacker, defender));
            if (mapEvent != null && mapEvent.IsSiegeOutside && mapEvent.MapEventSettlement != null)
            {
                SiegeRec rec;
                if (_sieges.TryGetValue(mapEvent.MapEventSettlement, out rec))
                {
                    MarkRelief(rec, "siege-outside", null);
                }
            }
        }

        private void OnMapEventEnded(MapEvent mapEvent)
        {
            if (mapEvent == null)
            {
                return;
            }

            int[] men = new int[2];
            bool lordSide = false;
            var kingdoms = new List<string>[] { new List<string>(), new List<string>() };
            for (int side = 0; side < 2; side++)
            {
                BattleSideEnum which = side == 0 ? BattleSideEnum.Attacker : BattleSideEnum.Defender;
                foreach (MapEventParty mp in mapEvent.GetMapEventSide(which).Parties)
                {
                    men[side] += mp.HealthyManCountAtStart;
                    Kingdom k = mp.Party.MapFaction as Kingdom;
                    if (k != null)
                    {
                        if (!kingdoms[side].Contains(k.StringId))
                        {
                            kingdoms[side].Add(k.StringId);
                        }

                        if (mp.Party.MobileParty != null && mp.Party.MobileParty.IsLordParty)
                        {
                            lordSide = true;
                        }
                    }
                }
            }

            if (men[0] <= 0 || men[1] <= 0 || !lordSide || men[0] + men[1] < BattleMinMen)
            {
                return;
            }

            _battles++;
            float distance;
            int near = NearestFort(mapEvent.Position, out distance);
            var ln = new Ln("battle").F("day", DayNow()).S("type", mapEvent.EventType.ToString())
                .S("att", kingdoms[0].Count == 0 ? "-" : string.Join(",", kingdoms[0]))
                .S("def", kingdoms[1].Count == 0 ? "-" : string.Join(",", kingdoms[1]))
                .I("att_men", men[0]).I("def_men", men[1])
                .S("winner", mapEvent.WinningSide.ToString().ToLowerInvariant());
            if (near >= 0)
            {
                ln.S("fief", _forts[near].StringId).F("dist", distance, "F0").F("gate", _gate[near])
                    .S("ftype", _forts[near].IsTown ? "town" : "castle").S("fclass", _class0[near]);
            }

            Emit(ln);
        }

        private void OnDiplomacy(string kind, IFaction a, IFaction b, string detail)
        {
            if (!(a is Kingdom) && !(b is Kingdom))
            {
                return;
            }

            Emit(new Ln(kind).F("day", DayNow()).S("a", FactionId(a)).S("b", FactionId(b)).S("detail", detail));
        }

        // ---- daily / hourly ----------------------------------------------------------------------------

        private void OnHourly()
        {
            int aiCrashes = NavalInitiativeGuardModel.Caught;
            if (aiCrashes > _aiCrashes)
            {
                Emit(new Ln("ai-crash").F("day", DayNow()).I("count", aiCrashes - _aiCrashes));
                _aiCrashes = aiCrashes;
            }

            // One guard per stage: an exception in one must not cost the others their data.
            Guard("hourly-ended", () => FinishEndedSieges(false));
            Guard("hourly-relief", CheckReliefHourly);
            Guard("hourly-snapshots", HourlySnapshots);
            Guard("hourly-armies", HourlyArmies);
            Guard("hourly-army-passes", HourlyArmyPasses);
            Guard("hourly-threats", HourlyThreats);
        }

        private void OnDaily()
        {
            DailyTicks++;
            Guard("daily-whereabouts", DailyWhereabouts);
            Guard("daily-drill", DailyDrill);
            Guard("daily-armies", DailyArmies);
            Guard("daily-recovery", DailyRecovery);
            if (DailyTicks % MonthDays == 0)
            {
                Guard("month-gateways", ComputeGateways);
                Guard("month", WriteMonth);
                Guard("month-averages", WriteMonthlyAccumulators);
                Guard("month-player", WritePlayer);
                Guard("month-total", () => WriteTotal(false));
            }
        }

        // ---- monthly summary ---------------------------------------------------------------------------

        private void WriteMonth()
        {
            double day = DayNow();
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated)
                {
                    continue;
                }

                var garrisons = new List<double>();
                foreach (Settlement s in _forts)
                {
                    if (s.MapFaction == k && s.Town.GarrisonParty != null)
                    {
                        garrisons.Add(Men(s.Town.GarrisonParty));
                    }
                }

                var golds = new List<double>();
                int under = 0;
                foreach (Clan c in k.Clans)
                {
                    if (c.IsEliminated)
                    {
                        continue;
                    }

                    golds.Add(c.Gold);
                    if (c.Gold < GoldFloor)
                    {
                        under++;
                    }
                }

                int lords = 0;
                foreach (MobileParty p in k.AllParties)
                {
                    if (p != null && p.IsLordParty && p.IsActive)
                    {
                        lords++;
                    }
                }

                int wars = 0;
                foreach (Kingdom other in Kingdom.All)
                {
                    if (other != k && !other.IsEliminated && k.IsAtWarWith(other))
                    {
                        wars++;
                    }
                }

                double garSum = 0;
                foreach (double g in garrisons)
                {
                    garSum += g;
                }

                Emit(new Ln("month").F("day", day, "F1").S("kingdom", k.StringId).I("fiefs", k.Fiefs.Count)
                    .F("strength", k.CurrentTotalStrength, "F0").I("lords", lords).I("armies", k.Armies.Count)
                    .I("wars", wars).I("garrison_sum", (long)garSum).F("garrison_median", Median(garrisons), "F0")
                    .I("clans", golds.Count).F("gold_median", Median(golds), "F0").I("clans_under_8000", under));
            }
        }

        private void WriteTotal(bool final)
        {
            int flipped2 = 0;
            foreach (int n in _flips.Values)
            {
                if (n >= 2)
                {
                    flipped2++;
                }
            }

            Emit(new Ln("total").F("day", DayNow(), "F1").I("owner_changes", _ownerChanges).I("flipped2", flipped2)
                .I("sieges_started", _siegesStarted).I("sieges_captured", _siegesCaptured).I("sieges_lifted", _siegesLifted)
                .I("battles", _battles).I("armies_created", _armiesCreated).I("armies_gone", _armiesGone)
                .I("episodes", _episodeCount).I("exceptions", ExceptionCount).I("ai_crashes", NavalInitiativeGuardModel.Caught).B("final", final));
        }

        private void WritePlayer()
        {
            Hero h = Hero.MainHero;
            MobileParty p = MobileParty.MainParty;
            Emit(new Ln("player").F("day", DayNow(), "F1").B("alive", h != null && h.IsAlive).B("prisoner", h != null && h.IsPrisoner)
                .B("in_event", p != null && p.MapEvent != null).I("party_men", Men(p)).B("party_active", p != null && p.IsActive));
        }
    }
}
