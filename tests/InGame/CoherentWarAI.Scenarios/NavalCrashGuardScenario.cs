using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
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
    /// the lord gets no target and the counter goes up by one. An exception of another origin must still
    /// come through. Then the same two parties are left to the game's own AI tick for two days: the
    /// campaign survives, the counter has moved and the log has at most one line per day.
    /// </summary>
    public sealed class NavalCrashGuardScenario : IScenario
    {
        private const float GridStep = 4f;
        private const float PirateOffset = 2f;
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
            ctx.Check("setup.on-by-default", settings.EnableNavalCrashGuard, "switched on by default",
                settings.EnableNavalCrashGuard.ToString());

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
                + pirates.Position.Face.FaceIndex + " at " + pirates.Position);

            int before = NavalInitiativeGuardModel.Caught;
            Exception guarded = Ask(model, lord, out AiBehavior behavior, out MobileParty target, out float score);
            ctx.Check("on.no-crash", guarded == null, "no exception with the guard on", guarded?.GetType().Name ?? "none");
            ctx.Check("on.no-target", behavior == AiBehavior.None && target == null && score == 0f,
                "None / no target / 0", behavior + " / " + (target?.StringId ?? "no target") + " / " + score);
            ctx.Check("on.counted", NavalInitiativeGuardModel.Caught == before + 1, (before + 1).ToString(),
                NavalInitiativeGuardModel.Caught.ToString());

            // No party at all: also a NullReferenceException, but not the one the guard is for.
            before = NavalInitiativeGuardModel.Caught;
            Exception foreign = Ask(model, null, out _, out _, out _);
            ctx.Check("on.other-errors-pass", foreign is NullReferenceException && NavalInitiativeGuardModel.Caught == before,
                "exception of another origin comes through uncounted",
                (foreign?.GetType().Name ?? "none") + ", count " + NavalInitiativeGuardModel.Caught + " (was " + before + ")");

            WarAiLog.Flush();
            int linesBefore = GuardLines();
            before = NavalInitiativeGuardModel.Caught;
            lord.SetMoveEngageParty(pirates, MobileParty.NavigationType.Naval);
            yield return ScenarioStep.Days(LiveDays);

            WarAiLog.Flush();
            int lines = GuardLines() - linesBefore;
            int live = NavalInitiativeGuardModel.Caught - before;
            ctx.Check("live.caught", live > 0, "the game's own AI tick ran into the case", live + " caught in " + LiveDays + " days");
            ctx.Check("live.log-lines", lines >= 1 && lines <= LiveDays, "1.." + LiveDays + " " + LogTag.Trim() + " lines",
                lines.ToString());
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

        /// <summary>Puts both parties on the emptiest spot and asks the model; null when nothing was thrown.</summary>
        private static Exception StageAndAsk(MobilePartyAIModel model, MobileParty lord, MobileParty pirates,
            List<CampaignVec2> spots)
        {
            foreach (CampaignVec2 spot in spots.OrderBy(s => PartiesAround(s, lord, pirates)).Take(5))
            {
                CampaignVec2 lordSpot = spot + new Vec2(PirateOffset, 0f);
                if (!IsOpenSea(lordSpot))
                {
                    continue;
                }
                pirates.SetSailAtPosition(spot);
                lord.SetSailAtPosition(lordSpot);
                lord.SetMoveEngageParty(pirates, MobileParty.NavigationType.Naval);
                Exception thrown = Ask(model, lord, out _, out _, out _);
                if (thrown != null)
                {
                    return thrown;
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
