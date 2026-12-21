using System;
using System.Collections.Generic;
using CoherentWarAI.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;

namespace CoherentWarAI.Scenarios
{
    // Armies (state per day, created, gone, gathering), threat episodes (pre-siege reinforcement and owner
    // reaction), lord whereabouts, troop distribution and the drill economy of the long-term recorder.
    internal sealed partial class LongTermRecorder
    {
        // ======================================================================================== armies

        private sealed class ArmyRec
        {
            public string Id;
            public double CreatedDay;
            public bool Gathering;
            public bool TookPart;
        }

        private readonly Dictionary<Army, ArmyRec> _armies = new Dictionary<Army, ArmyRec>();

        private ArmyRec RecOf(Army a)
        {
            ArmyRec rec;
            if (!_armies.TryGetValue(a, out rec))
            {
                Hero leader = a.LeaderParty == null ? null : a.LeaderParty.LeaderHero;
                rec = new ArmyRec
                {
                    Id = Id(leader ?? a.ArmyOwner) + "@" + ((int)Math.Floor(DayNow())).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    CreatedDay = DayNow(),
                    Gathering = a.IsWaitingForArmyMembers(),
                };
                _armies[a] = rec;
            }

            return rec;
        }

        private void ScanExistingArmies()
        {
            foreach (Kingdom k in Kingdom.All)
            {
                foreach (Army a in k.Armies)
                {
                    RecOf(a);
                }
            }
        }

        private void MarkArmyParticipation(PartyBase party)
        {
            Army army = party == null || party.MobileParty == null ? null : party.MobileParty.Army;
            ArmyRec rec;
            if (army != null && _armies.TryGetValue(army, out rec))
            {
                rec.TookPart = true;
            }
        }

        private static Settlement ArmyTarget(Army a)
        {
            return (a.AiBehaviorObject as Settlement) ?? (a.LeaderParty == null ? null : a.LeaderParty.TargetSettlement);
        }

        private static string TargetSide(Kingdom k, Settlement target)
        {
            if (target == null)
            {
                return "none";
            }

            if (target.MapFaction == k)
            {
                return "own";
            }

            return target.MapFaction != null && k.IsAtWarWith(target.MapFaction) ? "enemy" : "other";
        }

        /// <summary>
        /// Army state from vanilla facts, first match wins:
        /// gathering   = Army.IsWaitingForArmyMembers();
        /// besieging   = leader party has a BesiegerCamp (siege established);
        /// assaulting  = leader in a siege-assault map event against a fief that is not ours;
        /// defending   = leader in any map event at / for a fief of ours, or DefendSettlement toward an own fief not under siege;
        /// relieving   = leader in a siege-outside or sally-out map event at an own fief, or DefendSettlement toward an own fief under siege;
        /// raiding     = leader behaviour RaidSettlement;
        /// patrolling  = leader behaviour PatrolAroundPoint;
        /// travelling  = leader behaviour GoToSettlement, BesiegeSettlement or AssaultSettlement (on the way, no siege yet);
        /// other       = everything else (field battle away from fiefs, Hold, engage party ...).
        /// </summary>
        private static string ArmyState(Army a, Kingdom k, Settlement target)
        {
            MobileParty leader = a.LeaderParty;
            if (leader == null)
            {
                return "other";
            }

            if (a.IsWaitingForArmyMembers())
            {
                return "gathering";
            }

            if (leader.BesiegerCamp != null)
            {
                return "besieging";
            }

            MapEvent me = leader.MapEvent;
            if (me != null)
            {
                Settlement at = me.MapEventSettlement;
                bool own = at != null && at.MapFaction == k;
                if (me.IsSiegeAssault && !own)
                {
                    return "assaulting";
                }

                if (own && (me.IsSiegeOutside || me.IsSallyOut))
                {
                    return "relieving";
                }

                if (own)
                {
                    return "defending";
                }

                return "other";
            }

            switch (leader.DefaultBehavior)
            {
                case AiBehavior.RaidSettlement:
                    return "raiding";
                case AiBehavior.PatrolAroundPoint:
                    return "patrolling";
                case AiBehavior.DefendSettlement:
                    return target != null && target.MapFaction == k && target.IsUnderSiege ? "relieving" : "defending";
                case AiBehavior.GoToSettlement:
                case AiBehavior.BesiegeSettlement:
                case AiBehavior.AssaultSettlement:
                    return "travelling";
                default:
                    return "other";
            }
        }

        private void DailyArmies()
        {
            double day = DayNow();
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated)
                {
                    continue;
                }

                foreach (Army a in k.Armies)
                {
                    Guard("daily-army", () =>
                    {
                        ArmyRec rec = RecOf(a);
                        Settlement target = ArmyTarget(a);
                        Emit(new Ln("army").F("day", day).S("kingdom", k.StringId).S("id", rec.Id).I("parties", a.Parties.Count)
                            .I("men", a.TotalManCount).S("state", ArmyState(a, k, target)).S("target", Id(target))
                            .S("side", TargetSide(k, target))
                            .S("beh", a.LeaderParty == null ? "-" : a.LeaderParty.DefaultBehavior.ToString())
                            .B("waiting", a.IsWaitingForArmyMembers()));
                    });
                }
            }
        }

        private void HourlyArmies()
        {
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated)
                {
                    continue;
                }

                foreach (Army a in k.Armies)
                {
                    Guard("hourly-army", () =>
                    {
                        ArmyRec rec = RecOf(a);
                        MobileParty leader = a.LeaderParty;
                        if (leader != null && (leader.MapEvent != null || leader.BesiegerCamp != null))
                        {
                            rec.TookPart = true;
                        }

                        if (rec.Gathering && !a.IsWaitingForArmyMembers())
                        {
                            rec.Gathering = false;
                            Emit(new Ln("army-depart").F("day", DayNow()).S("kingdom", k.StringId).S("id", rec.Id)
                                .F("gather_days", DayNow() - rec.CreatedDay).I("men", a.TotalManCount).I("parties", a.Parties.Count));
                        }
                    });
                }
            }
        }

        // ================================================================================= army passes

        // Two armies of kingdoms at war whose leaders come within the vanilla scan radius of
        // AiEngagePartyBehavior (NeededMaximumLandDistanceForEncounteringMobileParty * 45): vanilla lets an army
        // leader that is not a defender army skip that scan, so such armies can pass without a fight.
        // The episode logic is engine-free (ArmyEncounterTracker); this part only samples and writes the line.

        private ArmyEncounterTracker _passes;
        private Dictionary<string, Kingdom> _passKingdoms;

        private void HourlyArmyPasses()
        {
            if (_passes == null)
            {
                _passKingdoms = new Dictionary<string, Kingdom>();
                _passes = new ArmyEncounterTracker((a, b) =>
                {
                    Kingdom ka, kb;
                    return _passKingdoms.TryGetValue(a, out ka) && _passKingdoms.TryGetValue(b, out kb) && ka.IsAtWarWith(kb);
                });
                // Marks the log as measuring passes, so the analyzer tells "no passes" from "not measured".
                Emit(new Ln("army-pass-on").F("day", DayNow()));
            }

            var samples = new List<ArmyEncounterSample>();
            var leaders = new List<Army>();
            _passKingdoms.Clear();
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated)
                {
                    continue;
                }

                _passKingdoms[k.StringId] = k;
                foreach (Army a in k.Armies)
                {
                    MobileParty leader = a.LeaderParty;
                    if (leader == null)
                    {
                        continue;
                    }

                    samples.Add(new ArmyEncounterSample
                    {
                        Id = RecOf(a).Id, Kingdom = k.StringId, X = leader.Position.X, Y = leader.Position.Y,
                        ArmyType = a.ArmyType.ToString(), Behavior = leader.DefaultBehavior.ToString(), Men = a.TotalManCount,
                        Sheltered = (leader.CurrentSettlement != null && leader.CurrentSettlement.IsFortification) || leader.IsCurrentlyAtSea
                    });
                    leaders.Add(a);
                }
            }

            float radius = Campaign.Current.Models.EncounterModel.NeededMaximumLandDistanceForEncounteringMobileParty * 45f;
            MarkRunningPassBattles(leaders);
            EmitPasses(_passes.Update(HoursNow(), samples, radius));
            MarkRunningPassBattles(leaders);
        }

        /// <summary>Marks battles that run now (before the update for episodes that end this hour, after it for new ones).</summary>
        private void MarkRunningPassBattles(List<Army> leaders)
        {
            if (_passes.OpenCount == 0)
            {
                return;
            }

            var seen = new HashSet<MapEvent>();
            foreach (Army a in leaders)
            {
                foreach (MobileParty p in a.Parties)
                {
                    if (p != null && p.MapEvent != null && seen.Add(p.MapEvent))
                    {
                        MarkPassBattle(p.MapEvent, null, null);
                    }
                }
            }
        }

        /// <summary>A map event with a party of one army on one side and a party of another on the other side marks their open pass.</summary>
        private void MarkPassBattle(MapEvent mapEvent, PartyBase attacker, PartyBase defender)
        {
            if (_passes == null || _passes.OpenCount == 0 || mapEvent == null)
            {
                return;
            }

            var sides = new[] { new HashSet<string>(), new HashSet<string>() };
            for (int side = 0; side < 2; side++)
            {
                BattleSideEnum which = side == 0 ? BattleSideEnum.Attacker : BattleSideEnum.Defender;
                foreach (MapEventParty mp in mapEvent.GetMapEventSide(which).Parties)
                {
                    AddArmyId(sides[side], mp.Party);
                }

                AddArmyId(sides[side], side == 0 ? attacker : defender);
            }

            foreach (string x in sides[0])
            {
                foreach (string y in sides[1])
                {
                    _passes.MarkBattle(x, y);
                }
            }
        }

        private void AddArmyId(HashSet<string> into, PartyBase party)
        {
            Army army = party == null || party.MobileParty == null ? null : party.MobileParty.Army;
            if (army != null)
            {
                into.Add(RecOf(army).Id);
            }
        }

        private void EmitPasses(List<ArmyEncounter> episodes)
        {
            foreach (ArmyEncounter e in episodes)
            {
                Emit(new Ln("army-pass").F("day", e.StartHour / 24.0 - _t0Days).S("ka", e.KingdomA).S("kb", e.KingdomB)
                    .S("ida", e.IdA).S("idb", e.IdB).S("type_a", e.TypeA.ToLowerInvariant()).S("type_b", e.TypeB.ToLowerInvariant())
                    .S("beh_a", e.BehaviorA).S("beh_b", e.BehaviorB).I("men_a", e.MenA).I("men_b", e.MenB)
                    .F("min", e.MinDistance, "F1").F("r", e.Radius, "F1").S("r_kind", "land").F("hours", e.DurationHours, "F0")
                    .B("battle", e.Battle).B("open", e.Open).S("end", e.End));
            }
        }

        private void FlushArmyPasses()
        {
            if (_passes != null)
            {
                EmitPasses(_passes.Flush(HoursNow()));
            }
        }

        private void OnArmyCreated(Army army)
        {
            _armiesCreated++;
            ArmyRec rec = RecOf(army);
            Kingdom k = army.Kingdom;
            MobileParty leader = army.LeaderParty;
            Settlement target = ArmyTarget(army);
            var called = new List<string>();
            foreach (MobileParty p in army.Parties)
            {
                if (p == null || p == leader || leader == null)
                {
                    continue;
                }

                float dl = Dist(p.Position, leader.Position);
                float dt = target == null ? -1f : Dist(p.Position, target.GatePosition);
                called.Add(Id(p.LeaderHero) + ":" + ((int)dl).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ":" + ((int)dt).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            Emit(new Ln("army-created").F("day", DayNow()).S("kingdom", Id(k)).S("id", rec.Id).S("leader", Id(leader == null ? null : leader.LeaderHero))
                .I("parties", army.Parties.Count).I("men", army.TotalManCount).S("target", Id(target))
                .S("side", k == null ? "none" : TargetSide(k, target)).S("type", army.ArmyType.ToString().ToLowerInvariant())
                .B("gathering", rec.Gathering).S("called", called.Count == 0 ? "-" : string.Join(",", called)));
        }

        private void OnArmyDispersed(Army army, Army.ArmyDispersionReason reason)
        {
            _armiesGone++;
            ArmyRec rec = RecOf(army);
            _armies.Remove(army);
            Emit(new Ln("army-gone").F("day", DayNow()).S("kingdom", Id(army.Kingdom)).S("id", rec.Id)
                .S("reason", reason.ToString()).F("lifetime", DayNow() - rec.CreatedDay).B("took_part", rec.TookPart));
        }

        // ================================================================================ threat episodes

        private const float ThreatMinMen = 100f;
        private const double ThreatHysteresisHours = 12.0;
        private const double ThreatMaxHours = 240.0;

        private sealed class LordRec
        {
            public string Hero;
            public string Clan;
            public bool IsOwner;
            public bool IsOwnerClan;
            public int Men;
            public float Dist0;
            public double ReactH = -1;
            public bool Entered;
            public double EnterH;
            public string Phase = "none";
        }

        private sealed class Episode
        {
            public int No;
            public Settlement Fief;
            public double StartH;
            public double LastHostileH;
            public bool Sieged;
            public double SiegeH;
            public int DefAtSiege;
            public Clan OwnerClan;
            public Dictionary<string, LordRec> Lords = new Dictionary<string, LordRec>();
            public Dictionary<MobileParty, float> StartDist = new Dictionary<MobileParty, float>();
            public HashSet<MobileParty> InsideAtStart = new HashSet<MobileParty>();
            public int PreLords;
            public int PreMen;
            public int SiegeLords;
            public int SiegeMen;
            public int InsideMenAtStart;
        }

        private readonly Dictionary<Settlement, Episode> _episodes = new Dictionary<Settlement, Episode>();
        private int _episodeCount;
        private int _aiCrashes;

        private static Settlement HostileTarget(MobileParty p, Army army)
        {
            Settlement t = army == null ? null : army.AiBehaviorObject as Settlement;
            if (t == null && (p.DefaultBehavior == AiBehavior.BesiegeSettlement || p.DefaultBehavior == AiBehavior.AssaultSettlement))
            {
                t = p.TargetSettlement;
            }

            if (t == null && (p.ShortTermBehavior == AiBehavior.BesiegeSettlement || p.ShortTermBehavior == AiBehavior.AssaultSettlement))
            {
                t = p.ShortTermTargetSettlement;
            }

            return t;
        }

        private Episode StartEpisode(Settlement t, MobileParty hostile, Kingdom hostileKingdom, int men, Inside d, double nowH)
        {
            var ep = new Episode
            {
                No = ++_episodeCount,
                Fief = t,
                StartH = nowH,
                LastHostileH = nowH,
                OwnerClan = t.OwnerClan,
                InsideMenAtStart = d.Total,
            };
            _episodes[t] = ep;

            Kingdom dk = t.MapFaction as Kingdom;
            int lords = 0;
            if (dk != null)
            {
                foreach (MobileParty p in dk.AllParties)
                {
                    if (p == null || !p.IsLordParty || !p.IsActive || p.IsMainParty || p.LeaderHero == null)
                    {
                        continue;
                    }

                    lords++;
                    ep.StartDist[p] = Dist(p.Position, t.GatePosition);
                    if (p.CurrentSettlement == t)
                    {
                        ep.InsideAtStart.Add(p);
                    }
                }
            }

            Hero owner = t.OwnerClan == null ? null : t.OwnerClan.Leader;
            float dist = Dist(hostile.Position, t.GatePosition);
            int fi;
            _fortIndex.TryGetValue(t, out fi);
            Emit(new Ln("threat-start").F("day", DayNow()).I("ep", ep.No).S("fief", t.StringId).S("kingdom", FactionId(t.MapFaction))
                .S("owner_clan", Id(t.OwnerClan)).S("owner", Id(owner)).S("besieger", hostileKingdom.StringId)
                .S("hostile", Id(hostile.LeaderHero)).I("men", men).F("dist", dist, "F0").F("eta_h", dist / Math.Max(1f, hostile.Speed), "F0")
                .I("def_garrison", d.Garrison).I("def_militia", d.Militia).I("def_lords", d.LordParties).I("def_lord_men", d.LordMen)
                .I("lords", lords).F("owner_dist", DistOf(owner, t), "F0").S("owner_act", ActivityOf(owner, t))
                .F("gate", _gate[fi]).S("class0", _class0[fi]));
            return ep;
        }

        private void HourlyThreats()
        {
            double nowH = HoursNow();

            foreach (MobileParty p in MobileParty.AllLordParties)
            {
                if (p == null || !p.IsActive || p.IsMainParty || p.LeaderHero == null)
                {
                    continue;
                }

                Army army = p.Army;
                if (army != null && army.LeaderParty != p)
                {
                    continue;
                }

                int men = army != null ? army.TotalManCount : Men(p);
                if (men < ThreatMinMen)
                {
                    continue;
                }

                Kingdom k = p.MapFaction as Kingdom;
                Settlement t = k == null || p.BesiegerCamp != null ? null : HostileTarget(p, army);
                if (t == null || !IsFort(t))
                {
                    continue;
                }

                Kingdom dk = t.MapFaction as Kingdom;
                if (dk == null || dk == k || !k.IsAtWarWith(dk))
                {
                    continue;
                }

                Episode ep;
                if (_episodes.TryGetValue(t, out ep))
                {
                    ep.LastHostileH = nowH;
                    continue;
                }

                Inside d = DefendersOf(t);
                // Men stand in for strength: the hostile group must be at least half of what is inside.
                if (men >= 0.5 * d.Total)
                {
                    StartEpisode(t, p, k, men, d, nowH);
                }
            }

            if (_episodes.Count == 0)
            {
                return;
            }

            foreach (Episode ep in new List<Episode>(_episodes.Values))
            {
                Episode current = ep;
                Guard("threat-episode", () => TickEpisode(current, nowH));
            }
        }

        private void TickEpisode(Episode ep, double nowH)
        {
            if (_ended.ContainsKey(ep.Fief))
            {
                return; // siege over, outcome pending: whoever arrives now is not a reaction to it
            }

            if (!ep.Sieged)
            {
                if (nowH - ep.StartH > ThreatMaxHours)
                {
                    EndEpisode(ep, "timeout", "none", DayNow(), nowH);
                    return;
                }

                if (nowH - ep.LastHostileH > ThreatHysteresisHours)
                {
                    EndEpisode(ep, "hostile-left", "none", DayNow(), nowH);
                    return;
                }
            }

            Kingdom dk = ep.Fief.MapFaction as Kingdom;
            if (dk == null)
            {
                return;
            }

            foreach (MobileParty p in dk.AllParties)
            {
                if (p == null || !p.IsLordParty || !p.IsActive || p.IsMainParty || p.LeaderHero == null)
                {
                    continue;
                }

                bool inside = p.CurrentSettlement == ep.Fief;
                if (inside && ep.InsideAtStart.Contains(p))
                {
                    continue;
                }

                if (!inside && !(TargetsFief(p, ep.Fief)
                    && (p.DefaultBehavior == AiBehavior.DefendSettlement || p.DefaultBehavior == AiBehavior.GoToSettlement
                        || (p.Army != null && p.Army.AiBehaviorObject == ep.Fief))))
                {
                    continue;
                }

                Hero h = p.LeaderHero;
                LordRec rec;
                if (!ep.Lords.TryGetValue(h.StringId, out rec))
                {
                    float d0;
                    if (!ep.StartDist.TryGetValue(p, out d0))
                    {
                        d0 = Dist(p.Position, ep.Fief.GatePosition);
                    }

                    rec = new LordRec
                    {
                        Hero = h.StringId,
                        Clan = Id(h.Clan),
                        IsOwner = ep.OwnerClan != null && ep.OwnerClan.Leader == h,
                        IsOwnerClan = ep.OwnerClan != null && h.Clan == ep.OwnerClan,
                        Men = Men(p),
                        Dist0 = d0,
                        ReactH = nowH - ep.StartH,
                    };
                    ep.Lords[h.StringId] = rec;
                }

                if (inside && !rec.Entered)
                {
                    rec.Entered = true;
                    rec.EnterH = nowH - ep.StartH;
                    rec.Men = Men(p);
                    rec.Phase = ep.Sieged ? "during" : "before";
                    if (ep.Sieged)
                    {
                        ep.SiegeLords++;
                        ep.SiegeMen += rec.Men;
                    }
                    else
                    {
                        ep.PreLords++;
                        ep.PreMen += rec.Men;
                    }
                }
            }
        }

        private void OnSiegeStartedThreat(SiegeEvent siege, Settlement s, Inside d, int men)
        {
            double nowH = HoursNow();
            Episode ep;
            if (!_episodes.TryGetValue(s, out ep))
            {
                MobileParty leader = siege.BesiegerCamp.LeaderParty;
                Kingdom k = leader == null ? null : leader.MapFaction as Kingdom;
                if (leader == null || k == null)
                {
                    return;
                }

                ep = StartEpisode(s, leader, k, men, d, nowH);
            }

            ep.Sieged = true;
            ep.SiegeH = nowH - ep.StartH;
            ep.DefAtSiege = d.Total;
        }

        private void OnSiegeEndedThreat(Settlement s, bool captured, double endDay, double endH)
        {
            Episode ep;
            if (_episodes.TryGetValue(s, out ep))
            {
                EndEpisode(ep, captured ? "siege-captured" : "siege-lifted", captured ? "captured" : "lifted", endDay, endH);
            }
        }

        private void EndEpisode(Episode ep, string reason, string outcome, double endDay, double endH)
        {
            _episodes.Remove(ep.Fief);
            foreach (LordRec r in ep.Lords.Values)
            {
                Emit(new Ln("threat-lord").I("ep", ep.No).S("fief", ep.Fief.StringId).S("hero", r.Hero).S("clan", r.Clan)
                    .B("owner", r.IsOwner).B("owner_clan", r.IsOwnerClan).I("men", r.Men).F("dist0", r.Dist0, "F0")
                    .F("react_h", r.ReactH, "F1").B("entered", r.Entered).F("enter_h", r.Entered ? r.EnterH : -1, "F1")
                    .S("phase", r.Phase));
            }

            Emit(new Ln("threat-end").F("day", endDay).I("ep", ep.No).S("fief", ep.Fief.StringId).S("reason", reason)
                .F("dur_h", endH - ep.StartH, "F0").B("siege", ep.Sieged).F("siege_h", ep.Sieged ? ep.SiegeH : -1, "F0")
                .I("pre_lords", ep.PreLords).I("pre_men", ep.PreMen).I("siege_lords", ep.SiegeLords).I("siege_men", ep.SiegeMen)
                .I("def_start", ep.InsideMenAtStart).I("def_siege", ep.DefAtSiege).S("outcome", outcome));
        }

        // =========================================================================== whereabouts, troops

        private sealed class KAcc
        {
            public int Days;
            public double[] Own = new double[6];
            public double[] Kin = new double[5];
            public double Wander;
            public double Prisoners;
            public double NoParty;
            public double Lords;
            public double FieldOwn;
            public double FieldEnemy;
            public double FieldOther;
            public double EnemyDistMen;
            public double Garrison;
            public double Militia;
            public double Surcharge;
            public double Wage;
            public int ClanDaysUnder;
            public HashSet<string> ClansUnder = new HashSet<string>();
        }

        private Dictionary<Kingdom, KAcc> _acc = new Dictionary<Kingdom, KAcc>();

        private KAcc AccOf(Kingdom k)
        {
            KAcc a;
            if (!_acc.TryGetValue(k, out a))
            {
                a = new KAcc();
                _acc[k] = a;
            }

            return a;
        }

        private static int Bucket(float dist)
        {
            float days = dist / UnitsPerDay;
            return days < 0.5f ? 0 : days < 1f ? 1 : days < 2f ? 2 : days < 4f ? 3 : 4;
        }

        private void DailyWhereabouts()
        {
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated)
                {
                    continue;
                }

                KAcc acc = AccOf(k);
                acc.Days++;
                foreach (Hero h in k.AliveLords)
                {
                    if (h.IsPrisoner)
                    {
                        acc.Prisoners++;
                    }
                    else if (h.PartyBelongedTo == null)
                    {
                        acc.NoParty++;
                    }
                }
            }

            foreach (Settlement s in _forts)
            {
                Kingdom k = s.MapFaction as Kingdom;
                if (k != null && !k.IsEliminated)
                {
                    KAcc acc = AccOf(k);
                    acc.Garrison += Men(s.Town.GarrisonParty);
                    acc.Militia += s.Militia;
                }
            }

            foreach (MobileParty p in MobileParty.AllLordParties)
            {
                if (p == null || !p.IsActive || p.IsMainParty || p.LeaderHero == null)
                {
                    continue;
                }

                Kingdom k = p.MapFaction as Kingdom;
                if (k == null || k.IsEliminated)
                {
                    continue;
                }

                KAcc acc = AccOf(k);
                Clan clan = p.LeaderHero.Clan;
                bool hasFief = clan != null && clan.Fiefs.Count > 0;
                CampaignVec2 pos = p.Position;
                float nearest = float.MaxValue;
                Settlement nearestFort = null;
                float nearKingdom = float.MaxValue;
                float nearClan = float.MaxValue;
                foreach (Settlement s in _forts)
                {
                    float d = Dist(pos, s.GatePosition);
                    if (d < nearest)
                    {
                        nearest = d;
                        nearestFort = s;
                    }

                    IFaction f = s.MapFaction;
                    if (f == k && d < nearKingdom)
                    {
                        nearKingdom = d;
                    }

                    if (hasFief && s.OwnerClan == clan && d < nearClan)
                    {
                        nearClan = d;
                    }
                }

                acc.Lords++;
                if (nearKingdom < float.MaxValue)
                {
                    acc.Kin[Bucket(nearKingdom)]++;
                }

                if (!hasFief)
                {
                    acc.Own[5]++;
                }
                else if (nearClan < float.MaxValue)
                {
                    acc.Own[Bucket(nearClan)]++;
                }

                bool busy = p.Army != null || p.BesiegerCamp != null || p.MapEvent != null || p.CurrentSettlement != null
                    || p.DefaultBehavior == AiBehavior.DefendSettlement || p.DefaultBehavior == AiBehavior.BesiegeSettlement
                    || p.DefaultBehavior == AiBehavior.AssaultSettlement || p.DefaultBehavior == AiBehavior.RaidSettlement;
                if (!busy && nearKingdom > UnitsPerDay)
                {
                    acc.Wander++;
                }

                if (nearestFort != null)
                {
                    int men = Men(p);
                    IFaction f = nearestFort.MapFaction;
                    if (f == k)
                    {
                        acc.FieldOwn += men;
                    }
                    else if (f != null && k.IsAtWarWith(f))
                    {
                        acc.FieldEnemy += men;
                        acc.EnemyDistMen += men * (double)nearest;
                    }
                    else
                    {
                        acc.FieldOther += men;
                    }
                }
            }
        }

        // ============================================================================== drill economy

        private void DailyDrill()
        {
            foreach (Settlement s in _forts)
            {
                Clan clan = s.OwnerClan;
                Kingdom k = s.MapFaction as Kingdom;
                MobileParty garrison = s.Town.GarrisonParty;
                if (clan == null || clan == Clan.PlayerClan || k == null || garrison == null)
                {
                    continue;
                }

                // CoherentPartyWageModel.BaseTotalWage is internal; the public route is the itemised
                // "Border drill" line of TotalWageExplained, whose number is already in gold (factor x base).
                ExplainedNumber wage = garrison.TotalWageExplained;
                double surcharge = 0;
                foreach (var line in wage.GetLines())
                {
                    if (line.name != null && line.name.IndexOf("Border drill", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        surcharge += line.number;
                    }
                }

                KAcc acc = AccOf(k);
                acc.Wage += wage.ResultNumber;
                acc.Surcharge += surcharge;
                if (surcharge > 0 && clan.Gold < GoldFloor)
                {
                    acc.ClanDaysUnder++;
                    acc.ClansUnder.Add(clan.StringId);
                }
            }
        }

        private void WriteMonthlyAccumulators()
        {
            double day = DayNow();
            foreach (KeyValuePair<Kingdom, KAcc> pair in _acc)
            {
                KAcc a = pair.Value;
                string k = pair.Key.StringId;
                if (a.Days <= 0)
                {
                    continue;
                }

                double n = a.Days;
                Emit(new Ln("lords").F("day", day, "F1").S("kingdom", k).I("days", a.Days).F("n", a.Lords / n, "F1")
                    .F("clan_lt05", a.Own[0] / n, "F1").F("clan_05_1", a.Own[1] / n, "F1").F("clan_1_2", a.Own[2] / n, "F1")
                    .F("clan_2_4", a.Own[3] / n, "F1").F("clan_gt4", a.Own[4] / n, "F1").F("clan_nofief", a.Own[5] / n, "F1")
                    .F("kin_lt05", a.Kin[0] / n, "F1").F("kin_05_1", a.Kin[1] / n, "F1").F("kin_1_2", a.Kin[2] / n, "F1")
                    .F("kin_2_4", a.Kin[3] / n, "F1").F("kin_gt4", a.Kin[4] / n, "F1")
                    .F("wandering", a.Wander / n, "F1").F("prisoners", a.Prisoners / n, "F1").F("noparty", a.NoParty / n, "F1"));
                Emit(new Ln("troops").F("day", day, "F1").S("kingdom", k).F("field_own", a.FieldOwn / n, "F0")
                    .F("field_enemy", a.FieldEnemy / n, "F0").F("field_other", a.FieldOther / n, "F0")
                    .F("enemy_dist", a.FieldEnemy > 0 ? a.EnemyDistMen / a.FieldEnemy : -1, "F0")
                    .F("garrison", a.Garrison / n, "F0").F("militia", a.Militia / n, "F0"));
                Emit(new Ln("drill").F("day", day, "F1").S("kingdom", k).F("surcharge", a.Surcharge, "F0").F("wage", a.Wage, "F0")
                    .F("share", a.Wage > 0 ? a.Surcharge / a.Wage : 0, "F4").I("clan_days_under_8000", a.ClanDaysUnder)
                    .I("clans_under_8000", a.ClansUnder.Count));
            }

            _acc = new Dictionary<Kingdom, KAcc>();
        }
    }
}
