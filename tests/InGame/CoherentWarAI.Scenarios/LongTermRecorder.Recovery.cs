using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;

namespace CoherentWarAI.Scenarios
{
    // Recovery of lord parties after a lost battle (PartyRecoveryTracker).
    internal sealed partial class LongTermRecorder
    {
        private const int RecoveryStateDays = 7;

        // A lord party as it was before (or on joining) a map event: by the end of the event the capture step
        // has emptied the loser's roster and removed its leader.
        private struct PartySnapshot
        {
            public Hero Hero;
            public string Kingdom;
            public int Men;
            public float Strength;
            public float MeanTier;
        }

        private readonly Dictionary<MapEvent, Dictionary<PartyBase, PartySnapshot>> _snapshots =
            new Dictionary<MapEvent, Dictionary<PartyBase, PartySnapshot>>();

        private readonly PartyRecoveryTracker _recovery = new PartyRecoveryTracker();
        private readonly Dictionary<string, Hero> _recoveryHeroes = new Dictionary<string, Hero>();

        private static float MeanTierOf(TroopRoster roster)
        {
            int men = 0;
            long tiers = 0;
            for (int i = 0; roster != null && i < roster.Count; i++)
            {
                TroopRosterElement element = roster.GetElementCopyAtIndex(i);
                if (element.Character != null && !element.Character.IsHero)
                {
                    men += element.Number;
                    tiers += (long)element.Character.Tier * element.Number;
                }
            }

            return men == 0 ? 0f : (float)tiers / men;
        }

        /// <summary>Takes the snapshot of a lord party in a map event once; later calls keep the first.</summary>
        private void SnapshotParty(MapEvent mapEvent, PartyBase party)
        {
            MobileParty mobile = party == null ? null : party.MobileParty;
            if (mapEvent == null || mobile == null || !mobile.IsLordParty || mobile.LeaderHero == null)
            {
                return;
            }

            Dictionary<PartyBase, PartySnapshot> parties;
            if (!_snapshots.TryGetValue(mapEvent, out parties))
            {
                parties = new Dictionary<PartyBase, PartySnapshot>();
                _snapshots[mapEvent] = parties;
            }

            if (!parties.ContainsKey(party))
            {
                parties[party] = new PartySnapshot
                {
                    Hero = mobile.LeaderHero,
                    Kingdom = FactionId(party.MapFaction),
                    Men = Men(party),
                    Strength = party.EstimatedStrength,
                    MeanTier = MeanTierOf(party.MemberRoster),
                };
            }
        }

        private void SnapshotMapEvent(MapEvent mapEvent)
        {
            if (mapEvent == null || mapEvent.IsFinalized)
            {
                return;
            }

            for (int side = 0; side < 2; side++)
            {
                BattleSideEnum which = side == 0 ? BattleSideEnum.Attacker : BattleSideEnum.Defender;
                foreach (MapEventParty mp in mapEvent.GetMapEventSide(which).Parties)
                {
                    SnapshotParty(mapEvent, mp.Party);
                }
            }
        }

        // Parties that joined a running map event.
        private void HourlySnapshots()
        {
            foreach (MobileParty p in MobileParty.AllLordParties)
            {
                if (p != null && p.MapEvent != null)
                {
                    SnapshotParty(p.MapEvent, p.Party);
                }
            }
        }

        private void OnPartyLosses(MapEvent mapEvent)
        {
            Dictionary<PartyBase, PartySnapshot> parties;
            if (mapEvent == null || !_snapshots.TryGetValue(mapEvent, out parties))
            {
                return;
            }

            _snapshots.Remove(mapEvent);
            if (!mapEvent.HasWinner)
            {
                return;
            }

            string retreat = mapEvent.RetreatingSide == BattleSideEnum.Attacker ? "att"
                : mapEvent.RetreatingSide == BattleSideEnum.Defender ? "def" : "none";
            foreach (MapEventParty mp in mapEvent.GetMapEventSide(mapEvent.DefeatedSide).Parties)
            {
                PartySnapshot before;
                if (!parties.TryGetValue(mp.Party, out before))
                {
                    continue;
                }

                string hero = Id(before.Hero);
                Emit(new Ln("party-loss").F("day", DayNow()).S("hero", hero).S("kingdom", before.Kingdom)
                    .S("type", mapEvent.EventType.ToString()).I("men", before.Men).F("str", before.Strength, "F1")
                    .F("tier", before.MeanTier).I("men_after", Men(mp.Party)).F("str_after", mp.Party.EstimatedStrength, "F1")
                    .S("retreat", retreat));
                _recoveryHeroes[hero] = before.Hero;
                _recovery.Loss(hero, before.Kingdom, DayNow(), before.Strength, before.MeanTier);
            }
        }

        private void DailyRecovery()
        {
            foreach (PartyRecoveryTracker.Episode e in _recovery.Open())
            {
                Hero hero = _recoveryHeroes[e.Hero];
                MobileParty party = hero.PartyBelongedTo;
                bool leads = party != null && party.IsActive && party.LeaderHero == hero;
                float strength = leads ? party.Party.EstimatedStrength : 0f;
                float tier = leads ? MeanTierOf(party.MemberRoster) : 0f;
                PartyRecoveryTracker.Closed closed = _recovery.Update(e.Hero, DayNow(), strength, tier, !hero.IsAlive);
                if (closed != null)
                {
                    WriteRecovery(closed);
                }
                else if (DailyTicks % RecoveryStateDays == 0)
                {
                    Emit(new Ln("recovery-state").F("day", DayNow()).S("hero", e.Hero).S("kingdom", e.Kingdom)
                        .F("days", DayNow() - e.LossDay).F("str_ratio", strength / e.Strength)
                        .F("tier", tier).I("losses", e.Losses).B("has_party", leads));
                }
            }
        }

        private void FlushRecovery()
        {
            foreach (PartyRecoveryTracker.Closed closed in _recovery.Flush(DayNow()))
            {
                WriteRecovery(closed);
            }
        }

        private void WriteRecovery(PartyRecoveryTracker.Closed closed)
        {
            PartyRecoveryTracker.Episode e = closed.Episode;
            Emit(new Ln("recovery").F("day", DayNow()).S("hero", e.Hero).S("kingdom", e.Kingdom)
                .S("status", closed.Recovered ? "recovered" : "censored").S("reason", closed.Reason)
                .F("strength_days", e.StrengthDays).F("full_days", closed.FullDays).F("days", closed.Days)
                .I("losses", e.Losses));
        }
    }
}
