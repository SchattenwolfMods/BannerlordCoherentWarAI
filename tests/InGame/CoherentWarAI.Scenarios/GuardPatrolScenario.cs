using System.Collections.Generic;
using CoherentWarAI.Behaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TestRig.Harness.Logic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// G1: guard patrols. Picks a fortress of a realm at war (towns first) that passes the planner
    /// pre-checks (no detachment yet, caps allow, size above zero) and lies farthest from any enemy
    /// fortress, so the recalled patrol is not caught on its way home. Blocks the natural dispatch
    /// there, triggers one dispatch that skips only the trigger check, and checks the detachment size
    /// and that the garrison shrank by exactly that many men. Then it calls <c>RecallAll()</c> (the
    /// method behind the MCM button) and lets days pass until the detachment is merged back. Right
    /// after the patrol enters its fortress (after vanilla's own prisoner sale on entry) it gets 3
    /// enemy prisoners and one enemy lord. The merge is checked against the behaviour's own
    /// before/after record: the garrison gains exactly the merged men and their XP, all prisoners
    /// including the lord land in the fortress dungeon, and the patrol party is empty before it is
    /// destroyed. Recalls and unblocks in <c>finally</c>.
    /// </summary>
    public sealed class GuardPatrolScenario : IScenario
    {
        private const int MinRegulars = 80;
        private const int MaxDaysToMerge = 4;
        private const int TestPrisoners = 3;
        private const int TestHeroPrisoners = 1;

        public string Id => "coherentwarai.guard-patrol";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            Campaign campaign = Campaign.Current;
            ctx.Check("setup.campaign", campaign != null, "Campaign.Current != null", campaign != null ? "ok" : "null");
            if (campaign == null)
            {
                yield break;
            }

            foreach (ScenarioStep step in ScenarioWaits.WaitForMap())
            {
                yield return step;
            }
            bool mapReady = ScenarioWaits.IsMapReady();
            ctx.Check("setup.map-ready", mapReady, "map screen ready before acting", mapReady ? "ok" : "not ready");
            if (!mapReady)
            {
                yield break;
            }

            Settlement home = PickFortress(true) ?? PickFortress(false); // towns first (castles ran in earlier jobs)
            ctx.Check("setup.fortress", home != null,
                "a border fortress at war with at least " + MinRegulars + " regulars that passes the dispatch pre-checks",
                home?.StringId ?? "none found");
            if (home == null)
            {
                yield break;
            }

            MobileParty garrison = home.Town.GarrisonParty;
            int before = garrison.MemberRoster.TotalManCount;
            int regularsBefore = garrison.MemberRoster.TotalRegulars;
            ctx.Log("guard patrol: " + home.StringId + " garrison " + before + " men, " + regularsBefore + " regulars");

            Hero hero = null;
            bool heroInjected = false;
            GuardPatrolBehavior.ResetTestState();
            GuardPatrolBehavior.SetRecordMergesForTest(true);
            GuardPatrolBehavior.SetNaturalDispatchBlockedForTest(home, true);
            try
            {
                int sent = GuardPatrolBehavior.DispatchForTest(home);
                bool found = GuardPatrolBehavior.TryGetDetachment(home, out MobileParty party, out _);
                ctx.Check("dispatch.exists", found && sent > 0, "a detachment exists after one dispatch",
                    found ? sent + " men" : "none");
                if (!found || sent <= 0)
                {
                    yield break;
                }

                int minimum = 20; // PatrolMinDetachment default
                int maxShare = (int)(regularsBefore * 0.30f); // PatrolMaxGarrisonShare default
                ctx.Check("dispatch.size", sent >= minimum && sent <= maxShare,
                    minimum + ".." + maxShare + " men", sent.ToString());

                int after = garrison.MemberRoster.TotalManCount;
                ctx.Check("dispatch.garrison-shrank", after == before - sent,
                    "garrison " + (before - sent), after.ToString());
                ctx.Check("dispatch.troops-out", GuardPatrolBehavior.TroopsOut(home) == sent,
                    "TroopsOut " + sent, GuardPatrolBehavior.TroopsOut(home).ToString());

                yield return ScenarioStep.Ticks(2);

                // A few enemy prisoners in the patrol, put in right after it enters its home fortress. Vanilla
                // sells a party's regular prisoners on entering a friendly fortress (PartiesSellPrisonerCampaign-
                // Behavior on SettlementEntered; rig job 20261215-075705-aead: 0 of 3 left), so prisoners added
                // earlier never reach the merge. AfterSettlementEntered runs after that sale and before the
                // hourly tick that merges, so these exercise the merge's dungeon path.
                CharacterObject prisonerType = EnemyRegular(home);
                // One enemy lord hero as well: the merge hands heroes over through TransferPrisonerAction, not the roster move.
                hero = PickEnemyLord(home);
                int injected = 0;
                int garrisonPrisonersAtInject = -1;
                if (prisonerType != null)
                {
                    CampaignEvents.AfterSettlementEntered.AddNonSerializedListener(this, (entered, settlement, enteringHero) =>
                    {
                        if (injected == 0 && entered == party && settlement == home && party.IsActive)
                        {
                            party.PrisonRoster.AddToCounts(prisonerType, TestPrisoners);
                            injected = TestPrisoners;
                            // Re-checked here: the lord was picked at setup and may have got a party or been captured since.
                            if (hero != null && hero.IsAlive && !hero.IsPrisoner && hero.PartyBelongedTo == null)
                            {
                                TakePrisonerAction.Apply(party.Party, hero);
                                heroInjected = hero.IsPrisoner && hero.PartyBelongedToAsPrisoner == party.Party;
                            }
                            ctx.Log("guard patrol: injected " + injected + " regulars and hero " + (hero?.StringId ?? "none")
                                + " into " + party.StringId + " at " + settlement.StringId + " (hero injected: " + heroInjected + ")");
                            garrisonPrisonersAtInject = garrison.PrisonRoster.TotalManCount;
                        }
                    });
                }

                // A patrol beaten on its way home is destroyed by the battle (MapEventSide.HandleMapEventEnd), not
                // merged: rig job 20261215-094318-f8f4. Record who destroyed it so such a run fails with that reason.
                string lostTo = null;
                // Where the hero sits when the merge destroys the patrol. Checked instead of his state at the end of the
                // day step: vanilla frees captives on its own (daily escape, peace, owner change), rig job 20261215-103945-1e03.
                PartyBase heroHolderAtMerge = null;
                string heroReleasedBy = null;
                CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, (destroyed, destroyer) =>
                {
                    if (destroyed == party && destroyer != null)
                    {
                        lostTo = destroyer.Name?.ToString() ?? destroyer.Id;
                    }

                    if (destroyed == party && hero != null && hero.IsPrisoner)
                    {
                        heroHolderAtMerge = hero.PartyBelongedToAsPrisoner;
                    }
                });
                CampaignEvents.HeroPrisonerReleased.AddNonSerializedListener(this, (prisoner, capturer, faction, detail, notify) =>
                {
                    if (prisoner == hero)
                    {
                        heroReleasedBy = detail.ToString();
                    }
                });

                GuardPatrolBehavior.RecallAll();
                for (int day = 0; day < MaxDaysToMerge && party.IsActive; day++)
                {
                    yield return ScenarioStep.Days(1);
                }

                ctx.Check("recall.no-battle-loss", lostTo == null, "the patrol reached home without losing a battle",
                    lostTo == null ? "ok" : "destroyed in battle by " + lostTo);
                ctx.Check("recall.party-gone", !party.IsActive, "RecallAll brought the patrol home and merged it within "
                    + MaxDaysToMerge + " days", party.IsActive ? "still active" : "gone");
                ctx.Check("merge.troops-out-zero", GuardPatrolBehavior.TroopsOut(home) == 0, "TroopsOut 0",
                    GuardPatrolBehavior.TroopsOut(home).ToString());

                GuardPatrolBehavior.MergeRecord record = GuardPatrolBehavior.GetLastMergeForTest(home);
                ctx.Check("merge.recorded", record != null, "a merge record for " + home.StringId, record != null ? "ok" : "none");
                if (record == null)
                {
                    yield break;
                }

                ctx.Check("merge.men-exact", record.GarrisonMenAfter == record.GarrisonMenBefore + record.MenMerged
                    && record.MenMerged > 0 && record.MenMerged <= sent,
                    "garrison " + record.GarrisonMenBefore + " + merged = after (0 < merged <= " + sent + ")",
                    record.GarrisonMenBefore + " + " + record.MenMerged + " -> " + record.GarrisonMenAfter);
                ctx.Check("merge.xp-kept", record.GarrisonXpAfter == record.GarrisonXpBefore + record.XpMerged,
                    "garrison XP " + record.GarrisonXpBefore + " + " + record.XpMerged,
                    record.GarrisonXpAfter.ToString());
                int expectedMoved = injected + (heroInjected ? TestHeroPrisoners : 0);
                ctx.Check("merge.prisoners-injected", injected == TestPrisoners,
                    TestPrisoners + " enemy prisoners put into the patrol after it entered " + home.StringId,
                    prisonerType == null ? "no enemy kingdom at war" : injected.ToString());
                ctx.Check("merge.prisoners-in-dungeon", injected > 0 && record.PrisonersMoved == expectedMoved
                    && expectedMoved == TestPrisoners + TestHeroPrisoners
                    && record.DungeonPrisonersAfter == record.DungeonPrisonersBefore + expectedMoved,
                    "dungeon prisoners " + record.DungeonPrisonersBefore + " + " + expectedMoved + " (" + TestPrisoners
                    + " regulars + " + TestHeroPrisoners + " hero)",
                    record.DungeonPrisonersBefore + " + " + record.PrisonersMoved + " -> " + record.DungeonPrisonersAfter);
                ctx.Check("merge.hero-candidate", hero != null,
                    "an enemy lord without a party to take prisoner", hero?.StringId ?? "none found");
                ctx.Check("merge.hero-injected", heroInjected,
                    "the hero is a prisoner of the patrol after it entered " + home.StringId,
                    hero == null ? "no candidate" : heroInjected ? "ok" : "not a prisoner of the patrol");
                bool heroInDungeon = hero != null && heroHolderAtMerge == home.Party;
                ctx.Check("merge.hero-in-dungeon", heroInDungeon,
                    "hero " + (hero?.StringId ?? "none") + " is a prisoner of " + home.StringId + ", not of the patrol",
                    hero == null ? "no candidate" : "holder at merge=" + (heroHolderAtMerge?.Name?.ToString() ?? "none")
                    + (heroReleasedBy != null ? ", released afterwards by vanilla: " + heroReleasedBy : ""));
                ctx.Check("merge.garrison-party-no-prisoners", injected > 0
                    && garrison.PrisonRoster.TotalManCount == garrisonPrisonersAtInject,
                    "garrison party prisoners unchanged (" + garrisonPrisonersAtInject + ")",
                    garrison.PrisonRoster.TotalManCount.ToString());
                ctx.Check("merge.patrol-emptied", record.PatrolMembersLeft == 0 && record.PatrolPrisonersLeft == 0,
                    "patrol rosters empty before the party is destroyed",
                    record.PatrolMembersLeft + " men, " + record.PatrolPrisonersLeft + " prisoners");
                ctx.Log("guard patrol: sent " + sent + ", merged " + record.MenMerged + " men (xp " + record.XpMerged
                    + "), " + record.PrisonersMoved + " prisoners, garrison after " + record.GarrisonMenAfter);
            }
            finally
            {
                CampaignEvents.AfterSettlementEntered.ClearListeners(this);
                CampaignEvents.MobilePartyDestroyed.ClearListeners(this);
                CampaignEvents.HeroPrisonerReleased.ClearListeners(this);
                GuardPatrolBehavior.RecallAll();
                GuardPatrolBehavior.SetNaturalDispatchBlockedForTest(home, false);
                GuardPatrolBehavior.SetRecordMergesForTest(false);
                if (heroInjected && hero.IsPrisoner)
                {
                    // Last, so the unblocking above always runs: do not leave our captive in the campaign for later scenarios.
                    EndCaptivityAction.ApplyByReleasedByChoice(hero);
                }
            }
        }

        // An enemy lord with no party and not in captivity: TakePrisonerAction removes a party leader from his party
        // (RemovePartyLeader), which could disband it, so only partyless lords qualify. Clan leaders are left out so the
        // capture does not touch clan or kingdom leadership.
        private static Hero PickEnemyLord(Settlement home)
        {
            foreach (Hero candidate in Hero.AllAliveHeroes)
            {
                Kingdom kingdom = candidate.MapFaction as Kingdom;
                if (candidate.IsLord && candidate.IsAlive && candidate.IsActive && !candidate.IsChild && candidate != Hero.MainHero
                    && kingdom != null
                    && kingdom != home.MapFaction && kingdom.IsAtWarWith(home.MapFaction)
                    && candidate.Clan != null && candidate.Clan != Clan.PlayerClan && candidate.Clan.Leader != candidate
                    && !candidate.IsPrisoner
                    && candidate.PartyBelongedTo == null && candidate.PartyBelongedToAsPrisoner == null)
                {
                    return candidate;
                }
            }
            return null;
        }

        private static CharacterObject EnemyRegular(Settlement home)
        {
            foreach (Kingdom kingdom in Kingdom.All)
            {
                if (kingdom != home.MapFaction && kingdom.IsAtWarWith(home.MapFaction) && kingdom.Culture?.BasicTroop != null)
                {
                    return kingdom.Culture.BasicTroop;
                }
            }
            return null;
        }

        private static Settlement PickFortress(bool townsOnly)
        {
            Settlement best = null;
            float bestDistance = 0f;
            foreach (Settlement candidate in Settlement.All)
            {
                Kingdom realm = candidate.MapFaction as Kingdom;
                MobileParty garrison = candidate.Town?.GarrisonParty;
                if (!candidate.IsFortification || (townsOnly && !candidate.IsTown) || realm == null || realm.IsEliminated || candidate.OwnerClan == Clan.PlayerClan
                    || candidate.IsUnderSiege || garrison == null || !garrison.IsActive || garrison.MapEvent != null
                    || garrison.MemberRoster.TotalRegulars < MinRegulars
                    || GuardPatrolBehavior.TryGetDetachment(candidate, out _, out _)
                    || GuardPatrolBehavior.PlannedSizeForTest(candidate) <= 0)
                {
                    continue;
                }

                float nearestEnemy = float.MaxValue;
                foreach (Settlement other in Settlement.All)
                {
                    Kingdom otherRealm = other.MapFaction as Kingdom;
                    if (other.IsFortification && otherRealm != null && otherRealm != realm && realm.IsAtWarWith(otherRealm))
                    {
                        float distance = candidate.GatePosition.ToVec2().Distance(other.GatePosition.ToVec2());
                        if (distance < nearestEnemy)
                        {
                            nearestEnemy = distance;
                        }
                    }
                }
                // The safest qualifying fortress: farthest from any enemy fortress, so the recalled patrol is not
                // caught by an enemy lord on its short way home (that loss is normal play, not what is tested).
                if (nearestEnemy < float.MaxValue && (best == null || nearestEnemy > bestDistance))
                {
                    bestDistance = nearestEnemy;
                    best = candidate;
                }
            }
            return best;
        }
    }
}
