using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TestRig.Harness.Logic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// The War Sails pirate crash, forced. Looks for open sea whose map face has no closest port, puts a
    /// lord with ships and a pirate party there and asks the party AI model for the lord's initiative:
    /// with the guard switched off the DLC must throw (otherwise the scenario proves nothing), with it on
    /// the lord gets no target and the counter goes up by one. Against a stand-in that always throws, the
    /// guard must let the exception through as soon as one condition of its case is missing. Then the game's own AI tick runs for that lord and two days pass: the
    /// campaign survives, the counter has moved and the log has at most one line per day.
    /// </summary>
    public sealed class NavalCrashGuardScenario : IScenario
    {
        private const float GridStep = 4f;
        // Inside the range in which a lord attacks at once (5 x 1.5), outside the one in which the battle starts (1.5).
        private static readonly Vec2[] LordOffsets =
        {
            new Vec2(6f, 0f), new Vec2(-6f, 0f), new Vec2(0f, 6f), new Vec2(0f, -6f),
            new Vec2(4f, 0f), new Vec2(-4f, 0f), new Vec2(0f, 4f), new Vec2(0f, -4f)
        };
        private const int SpotsToTry = 60;
        private const int LiveDays = 2;
        private const string LogTag = "[Guard] ";

        public string Id => "coherentwarai.naval-crash-guard";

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

            MobilePartyAIModel model = campaign.Models.MobilePartyAIModel;
            ctx.Check("setup.guard-active", model is NavalInitiativeGuardModel, nameof(NavalInitiativeGuardModel),
                model.GetType().FullName);
            if (!(model is NavalInitiativeGuardModel))
            {
                yield break;
            }

            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            ctx.Check("setup.on-by-default", new CoherentWarAISettings().EnableNavalCrashGuard, "switched on by default",
                new CoherentWarAISettings().EnableNavalCrashGuard.ToString());

            List<CampaignVec2> spots = SpotsWithoutPort(campaign);
            ctx.Log("naval crash guard: " + spots.Count + " grid points at sea without a closest port");
            MobileParty pirates = MobileParty.AllBanditParties
                .Where(p => p.IsActive && p.IsCurrentlyAtSea && p.MapEvent == null)
                .OrderBy(p => p.Party.EstimatedStrength).FirstOrDefault();
            ctx.Check("setup.pirates", pirates != null, "a pirate party at sea", pirates?.StringId ?? "none");
            if (pirates == null || spots.Count == 0)
            {
                ctx.Check("setup.spot", spots.Count > 0, "open sea without a closest port", spots.Count.ToString());
                yield break;
            }

            MobileParty lord = null;
            Exception unguarded = null;
            settings.EnableNavalCrashGuard = false;
            try
            {
                foreach (MobileParty candidate in LordsWithShips().Take(10))
                {
                    unguarded = StageAndAsk(model, candidate, pirates, spots);
                    if (unguarded != null)
                    {
                        lord = candidate;
                        break;
                    }
                }
            }
            finally
            {
                settings.EnableNavalCrashGuard = true;
            }
            ctx.Check("off.crashes", unguarded is NullReferenceException,
                "NullReferenceException from the DLC with the guard switched off",
                unguarded == null ? "no exception for any lord" : unguarded.GetType().Name + " " + FirstFrame(unguarded));
            if (lord == null)
            {
                yield break;
            }
            ctx.Log("naval crash guard: lord " + lord.StringId + ", pirates " + pirates.StringId + " on face "
                + pirates.Position.Face.FaceIndex + " at " + pirates.Position + ", " + lord.Position.Distance(pirates.Position) + " apart");

            int before = NavalInitiativeGuardModel.Caught;
            Exception guarded = Ask(model, lord, out AiBehavior behavior, out MobileParty target, out float score);
            ctx.Check("on.no-crash", guarded == null, "no exception with the guard on", guarded?.GetType().Name ?? "none");
            ctx.Check("on.no-target", behavior == AiBehavior.None && target == null && score == 0f,
                "None / no target / 0", behavior + " / " + (target?.StringId ?? "no target") + " / " + score);
            ctx.Check("on.counted", NavalInitiativeGuardModel.Caught == before + 1, (before + 1).ToString(),
                NavalInitiativeGuardModel.Caught.ToString());

            CheckOnlyThatCase(ctx, lord, pirates);

            // Report what the staging above caught, so that the line the live part looks for is its own.
            NavalInitiativeGuardModel.FlushDaily();
            WarAiLog.Flush();
            int linesBefore = GuardLines();
            before = NavalInitiativeGuardModel.Caught;
            lord.SetMoveEngageParty(pirates, MobileParty.NavigationType.Naval);
            pirates.SetMoveModeHold();
            // The game's own AI tick of this lord (the new order asks for one), now instead of at its next turn:
            // by then the two may be in battle.
            lord.Ai.CheckPartyNeedsUpdate();
            int live = NavalInitiativeGuardModel.Caught - before;
            ctx.Check("live.caught", live > 0, "the game's own AI tick ran into the case", live + " caught");
            yield return ScenarioStep.Days(LiveDays);

            ctx.Log("naval crash guard: " + (NavalInitiativeGuardModel.Caught - before - live) + " more caught in " + LiveDays + " days");
            WarAiLog.Flush();
            int lines = GuardLines() - linesBefore;
            ctx.Check("live.log-lines", lines >= 1 && lines <= LiveDays, "1.." + LiveDays + " " + LogTag.Trim() + " lines",
                lines.ToString());
        }

        /// <summary>
        /// The same lord and pirates against a wrapped model that always throws: the guard catches its one
        /// case, and lets the exception through, uncounted, as soon as a single condition is not met.
        /// Moves both parties and puts them back.
        /// </summary>
        private static void CheckOnlyThatCase(IScenarioContext ctx, MobileParty lord, MobileParty pirates)
        {
            CampaignVec2 lordSpot = lord.Position;
            CampaignVec2 pirateSpot = pirates.Position;
            MobileParty otherLord = MobileParty.AllLordParties.First(p => p.IsActive && p != lord);
            Settlement port = Settlement.All.First(s => s.IsFortification && s.HasPort);
            CampaignVec2 seaWithPort = port.PortPosition;

            CheckPasses(ctx, "only.catches-its-case", false, lord, new FailingModel(AiBehavior.EngageParty, pirates, new NullReferenceException()));
            CheckPasses(ctx, "only.other-exception", true, lord, new FailingModel(AiBehavior.EngageParty, pirates, new InvalidOperationException()));
            CheckPasses(ctx, "only.no-engage", true, lord, new FailingModel(AiBehavior.FleeToPoint, pirates, new NullReferenceException()));
            CheckPasses(ctx, "only.no-target", true, lord, new FailingModel(AiBehavior.EngageParty, null, new NullReferenceException()));
            CheckPasses(ctx, "only.no-party", true, null, new FailingModel(AiBehavior.None, null, new NullReferenceException()));
            CheckPasses(ctx, "only.not-a-lord", true, pirates, new FailingModel(AiBehavior.EngageParty, pirates, new NullReferenceException()));

            CampaignVec2 otherSpot = otherLord.Position;
            otherLord.Position = pirateSpot;
            CheckPasses(ctx, "only.not-a-bandit", true, lord, new FailingModel(AiBehavior.EngageParty, otherLord, new NullReferenceException()));
            otherLord.Position = otherSpot;

            lord.IsCurrentlyAtSea = false;
            CheckPasses(ctx, "only.lord-on-land", true, lord, new FailingModel(AiBehavior.EngageParty, pirates, new NullReferenceException()));
            lord.SetSailAtPosition(lordSpot);

            pirates.SetSailAtPosition(seaWithPort);
            CheckPasses(ctx, "only.port-known", true, lord, new FailingModel(AiBehavior.EngageParty, pirates, new NullReferenceException()));
            pirates.SetSailAtPosition(pirateSpot);
        }

        private static void CheckPasses(IScenarioContext ctx, string name, bool passes, MobileParty party, FailingModel failing)
        {
            var guard = new NavalInitiativeGuardModel();
            guard.Initialize(failing);
            int before = NavalInitiativeGuardModel.Caught;
            Exception thrown = Ask(guard, party, out _, out _, out _);
            int counted = NavalInitiativeGuardModel.Caught - before;
            ctx.Check(name, passes ? thrown == failing.Thrown && counted == 0 : thrown == null && counted == 1,
                passes ? "exception comes through, not counted" : "caught and counted once",
                (thrown?.GetType().Name ?? "no exception") + ", counted " + counted);
        }

        /// <summary>Decides as told and then throws, like the DLC's model does.</summary>
        private sealed class FailingModel : DefaultMobilePartyAIModel
        {
            private readonly AiBehavior _behavior;
            private readonly MobileParty _target;

            public FailingModel(AiBehavior behavior, MobileParty target, Exception thrown)
            {
                _behavior = behavior;
                _target = target;
                Thrown = thrown;
            }

            public Exception Thrown { get; }

            public override void GetBestInitiativeBehavior(MobileParty mobileParty, out AiBehavior bestInitiativeBehavior,
                out MobileParty bestInitiativeTargetParty, out float bestInitiativeBehaviorScore, out Vec2 averageEnemyVec)
            {
                bestInitiativeBehavior = _behavior;
                bestInitiativeTargetParty = _target;
                bestInitiativeBehaviorScore = 1f;
                averageEnemyVec = Vec2.Zero;
                throw Thrown;
            }
        }

        private static IEnumerable<MobileParty> LordsWithShips()
        {
            return MobileParty.AllLordParties
                .Where(p => p.IsActive && !p.IsMainParty && p.LeaderHero != null && p.Army == null && p.MapEvent == null
                    && p.SiegeEvent == null && p.CurrentSettlement == null && p.HasNavalNavigationCapability
                    && p.MapFaction != null && p.MapFaction.IsKingdomFaction)
                .OrderByDescending(p => p.Party.EstimatedStrength)
                .ToList();
        }

        /// <summary>Puts both parties on one spot after the other, emptiest first, until the model throws; null when it never does.</summary>
        private static Exception StageAndAsk(MobilePartyAIModel model, MobileParty lord, MobileParty pirates,
            List<CampaignVec2> spots)
        {
            foreach (CampaignVec2 spot in spots.OrderBy(s => PartiesAround(s, lord, pirates)).Take(SpotsToTry))
            {
                pirates.SetSailAtPosition(spot);
                foreach (Vec2 offset in LordOffsets)
                {
                    CampaignVec2 lordSpot = spot + offset;
                    if (!IsOpenSea(lordSpot))
                    {
                        continue;
                    }
                    lord.SetSailAtPosition(lordSpot);
                    lord.SetMoveEngageParty(pirates, MobileParty.NavigationType.Naval);
                    Exception thrown = Ask(model, lord, out _, out _, out _);
                    if (thrown != null)
                    {
                        return thrown;
                    }
                }
            }
            return null;
        }

        private static Exception Ask(MobilePartyAIModel model, MobileParty lord, out AiBehavior behavior,
            out MobileParty target, out float score)
        {
            behavior = AiBehavior.None;
            target = null;
            score = 0f;
            try
            {
                model.GetBestInitiativeBehavior(lord, out behavior, out target, out score, out _);
                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        private static List<CampaignVec2> SpotsWithoutPort(Campaign campaign)
        {
            campaign.MapSceneWrapper.GetMapBorders(out Vec2 min, out Vec2 max, out _);
            var spots = new List<CampaignVec2>();
            for (float x = min.x; x <= max.x; x += GridStep)
            {
                for (float y = min.y; y <= max.y; y += GridStep)
                {
                    var spot = new CampaignVec2(new Vec2(x, y), false);
                    if (IsOpenSea(spot) && campaign.Models.MapDistanceModel
                            .GetClosestEntranceToFace(spot.Face, MobileParty.NavigationType.Naval).Item1 == null)
                    {
                        spots.Add(spot);
                    }
                }
            }
            return spots;
        }

        private static bool IsOpenSea(CampaignVec2 spot)
        {
            return spot.IsValid() && Campaign.Current.Models.PartyNavigationModel.IsTerrainTypeValidForNavigationType(
                Campaign.Current.MapSceneWrapper.GetFaceTerrainType(spot.Face), MobileParty.NavigationType.Naval);
        }

        private static int PartiesAround(CampaignVec2 spot, MobileParty lord, MobileParty pirates)
        {
            int count = 0;
            LocatableSearchData<MobileParty> data = MobileParty.StartFindingLocatablesAroundPosition(spot.ToVec2(), 30f);
            for (MobileParty p = MobileParty.FindNextLocatable(ref data); p != null; p = MobileParty.FindNextLocatable(ref data))
            {
                if (p != lord && p != pirates && p.IsCurrentlyAtSea)
                {
                    count++;
                }
            }
            return count;
        }

        private static string FirstFrame(Exception e)
        {
            return (e.StackTrace ?? string.Empty).Split('\n')[0].Trim();
        }

        private static int GuardLines()
        {
            string path = WarAiLog.FilePath;
            return path == null || !File.Exists(path) ? 0 : File.ReadLines(path).Count(l => l.StartsWith(LogTag, StringComparison.Ordinal));
        }
    }
}
