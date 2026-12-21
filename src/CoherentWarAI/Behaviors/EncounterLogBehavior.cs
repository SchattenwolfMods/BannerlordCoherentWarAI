using System;
using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Log only (T-0632): when two armies of realms at war come within vanilla's search radius for
    /// a fight, the log names both and later says whether they fought or passed each other. Changes
    /// nothing in the game. Episode rules in <see cref="ArmyEncounterTracker"/>, wording in
    /// <see cref="ArmyEncounterText"/>.
    /// </summary>
    public class EncounterLogBehavior : CampaignBehaviorBase
    {
        private readonly Dictionary<string, Kingdom> _kingdoms = new Dictionary<string, Kingdom>();
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        private ArmyEncounterTracker _tracker;

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnMapEventStarted);
        }

        /// <summary>Encounters are observed, not stored.</summary>
        public override void SyncData(IDataStore dataStore)
        {
        }

        private ArmyEncounterTracker Tracker
        {
            get
            {
                if (_tracker == null)
                {
                    _tracker = new ArmyEncounterTracker((a, b) =>
                    {
                        Kingdom ka, kb;
                        return _kingdoms.TryGetValue(a, out ka) && _kingdoms.TryGetValue(b, out kb) && ka.IsAtWarWith(kb);
                    });
                }
                return _tracker;
            }
        }

        private void OnHourlyTick()
        {
            if (!WarAiLog.Enabled)
            {
                return;
            }

            try
            {
                List<ArmyEncounterSample> samples = new List<ArmyEncounterSample>();
                Dictionary<string, Army> armies = new Dictionary<string, Army>();
                _kingdoms.Clear();
                foreach (Kingdom kingdom in Kingdom.All)
                {
                    if (kingdom == null || kingdom.IsEliminated)
                    {
                        continue;
                    }

                    _kingdoms[kingdom.StringId] = kingdom;
                    foreach (Army army in kingdom.Armies)
                    {
                        MobileParty leader = army?.LeaderParty;
                        if (leader?.LeaderHero == null)
                        {
                            continue;
                        }

                        string id = leader.LeaderHero.StringId;
                        armies[id] = army;
                        _names[id] = army.Name?.ToString() ?? id;
                        samples.Add(new ArmyEncounterSample
                        {
                            Id = id, Kingdom = kingdom.StringId, X = leader.Position.X, Y = leader.Position.Y,
                            ArmyType = army.ArmyType.ToString(), Behavior = leader.DefaultBehavior.ToString(), Men = army.TotalManCount,
                            Sheltered = (leader.CurrentSettlement != null && leader.CurrentSettlement.IsFortification) || leader.IsCurrentlyAtSea
                        });
                    }
                }

                // Land radius as in vanilla AiEngagePartyBehavior; armies at sea are sheltered (not sampled as near).
                float radius = Campaign.Current.Models.EncounterModel.NeededMaximumLandDistanceForEncounteringMobileParty * 45f;
                // Before the update so that an episode ending this hour still sees a battle that runs now,
                // after it so that a new episode sees one that already runs.
                MarkRunningBattles(armies);
                List<ArmyEncounter> ended = Tracker.Update(CampaignTime.Now.ToHours, samples, radius);
                MarkRunningBattles(armies);
                foreach (ArmyEncounter encounter in ended)
                {
                    try
                    {
                        LogEnd(encounter);
                    }
                    catch (Exception exception)
                    {
                        WarAiLog.ErrorOnce("EncounterLog.End", exception);
                    }
                }

                foreach (ArmyEncounter started in Tracker.Started)
                {
                    try
                    {
                        LogStart(started, armies);
                    }
                    catch (Exception exception)
                    {
                        WarAiLog.ErrorOnce("EncounterLog.Start", exception);
                    }
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("EncounterLog.Hourly", exception);
            }
        }

        private void OnMapEventStarted(MapEvent mapEvent, PartyBase attacker, PartyBase defender)
        {
            try
            {
                if (_tracker != null && _tracker.OpenCount > 0)
                {
                    Mark(mapEvent, attacker, defender);
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("EncounterLog.MapEvent", exception);
            }
        }

        /// <summary>A battle can begin between two hourly samples without passing OnMapEventStarted for both armies; look at running ones too.</summary>
        private void MarkRunningBattles(Dictionary<string, Army> armies)
        {
            if (Tracker.OpenCount == 0)
            {
                return;
            }

            HashSet<MapEvent> seen = new HashSet<MapEvent>();
            foreach (Army army in armies.Values)
            {
                foreach (MobileParty party in army.Parties)
                {
                    if (party?.MapEvent != null && seen.Add(party.MapEvent))
                    {
                        Mark(party.MapEvent, null, null);
                    }
                }
            }
        }

        private void Mark(MapEvent mapEvent, PartyBase attacker, PartyBase defender)
        {
            if (mapEvent == null)
            {
                return;
            }

            HashSet<string>[] sides = { new HashSet<string>(), new HashSet<string>() };
            for (int side = 0; side < 2; side++)
            {
                foreach (MapEventParty party in mapEvent.GetMapEventSide(side == 0 ? BattleSideEnum.Attacker : BattleSideEnum.Defender).Parties)
                {
                    AddArmy(sides[side], party.Party);
                }
                AddArmy(sides[side], side == 0 ? attacker : defender);
            }

            foreach (string a in sides[0])
            {
                foreach (string b in sides[1])
                {
                    Tracker.MarkBattle(a, b);
                }
            }
        }

        private static void AddArmy(HashSet<string> into, PartyBase party)
        {
            string id = party?.MobileParty?.Army?.LeaderParty?.LeaderHero?.StringId;
            if (id != null)
            {
                into.Add(id);
            }
        }

        private void LogStart(ArmyEncounter encounter, Dictionary<string, Army> armies)
        {
            WarAiLog.Count(DayFeatures.Encounters, DaySummary.Decisions);
            if (!WarAiLog.Diagnostics)
            {
                return;
            }

            Army a, b;
            if (!armies.TryGetValue(encounter.IdA, out a) || !armies.TryGetValue(encounter.IdB, out b))
            {
                return;
            }

            WarAiLog.Write("Encounter", WarAiLog.GameDate() + ": " + ArmyEncounterText.Start(Party(a), Party(b), encounter.MinDistance, encounter.Radius));
        }

        private void LogEnd(ArmyEncounter encounter)
        {
            if (encounter.Battle)
            {
                WarAiLog.Count(DayFeatures.Encounters, DayFeatures.Fought);
            }
            else if (encounter.End == "sep")
            {
                WarAiLog.Count(DayFeatures.Encounters, DayFeatures.Passed);
            }
            WarAiLog.WriteEvent("Encounter", ArmyEncounterText.End(NameOf(encounter.IdA), NameOf(encounter.IdB), encounter));
        }

        private string NameOf(string id)
        {
            string name;
            return _names.TryGetValue(id, out name) ? name : id;
        }

        private static ArmyEncounterParty Party(Army army)
        {
            MobileParty leader = army.LeaderParty;
            string role = WarPostureBehavior.IsMarshal(leader)
                ? "marshal"
                : WarPostureBehavior.GetPosture(leader) == Posture.Aggressive ? "attacker"
                : WarPostureBehavior.GetPosture(leader) == Posture.Defensive ? "defender" : "no role";
            string target = leader.TargetSettlement?.Name?.ToString();
            return new ArmyEncounterParty
            {
                Name = army.Name?.ToString() ?? WarAiLog.HeroRef(leader.LeaderHero),
                Kingdom = army.Kingdom?.Name?.ToString() ?? "?",
                Men = army.TotalManCount,
                ArmyType = army.ArmyType.ToString(),
                Role = role,
                Doing = target == null ? leader.DefaultBehavior.ToString() : leader.DefaultBehavior + " " + target
            };
        }
    }
}
