using System;
using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Short on-screen notices about the player's own realm at war: a newly sighted
    /// enemy army in or at the border of its territory, and a besieged realm fief.
    /// Read-only (nothing is commanded, nothing is saved) and silent while the player
    /// belongs to no kingdom. Each cause is announced at most once per 24 game hours
    /// (<see cref="MessageDebounce{TKey}"/>), and only from what the realm itself knows
    /// (<see cref="SightingNetworkBehavior.CollectKnownSightings"/>).
    ///
    /// Vanilla already announces a siege of a fief owned by the player's own clan
    /// (<c>DefaultLogsCampaignBehavior.OnSiegeEventStarted</c> checks
    /// <c>OwnerClan == Clan.PlayerClan</c>), so those are skipped here.
    /// </summary>
    public class WarMessageBehavior : CampaignBehaviorBase
    {
        /// <summary>
        /// How close to a realm settlement a sighted army counts as "at the border", as a
        /// fraction of the map's settlement spacing.
        /// </summary>
        private const float BorderReachFactor = 0.5f;

        /// <summary>
        /// After a load or session start, running sieges and armies are only recorded for this long, so a load does
        /// not re-announce everything. A siege or army that really starts inside this window is recorded too and
        /// announced only if it is still going once its 24 h debounce window has passed.
        /// </summary>
        private const float GraceHoursAfterLaunch = 6f;

        private readonly MessageDebounce<string> _sightingDebounce = new MessageDebounce<string>();
        private readonly MessageDebounce<string> _siegeDebounce = new MessageDebounce<string>();
        private readonly List<KnownSighting> _sightings = new List<KnownSighting>();

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            float until = (float)CampaignTime.Now.ToHours + GraceHoursAfterLaunch;
            _sightingDebounce.BeginGrace(until);
            _siegeDebounce.BeginGrace(until);
        }

        /// <summary>The announced-causes tables are session state only; nothing to save.</summary>
        public override void SyncData(IDataStore dataStore)
        {
        }

        private void OnHourlyTick()
        {
            try
            {
                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                Kingdom kingdom = Clan.PlayerClan?.Kingdom;
                if (settings == null || !settings.EnableWarMessages || kingdom == null || kingdom.IsEliminated)
                {
                    return;
                }

                float nowHours = (float)CampaignTime.Now.ToHours;
                _sightingDebounce.Prune(nowHours);
                _siegeDebounce.Prune(nowHours);

                if (settings.WarMessageSiege)
                {
                    AnnounceSieges(kingdom, nowHours);
                }
                if (settings.WarMessageSighting)
                {
                    AnnounceSightings(kingdom, settings, nowHours);
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("WarMessages.OnHourlyTick", exception);
            }
        }

        private void AnnounceSieges(Kingdom kingdom, float nowHours)
        {
            foreach (Settlement settlement in kingdom.Settlements)
            {
                // Own-clan fiefs: vanilla notifies already.
                if (!settlement.IsFortification || !settlement.IsUnderSiege || settlement.OwnerClan == Clan.PlayerClan)
                {
                    continue;
                }
                WarAiLog.Count(DayFeatures.WarMessages, DaySummary.Decisions);
                if (!_siegeDebounce.TryAnnounce(settlement.StringId, nowHours, 0f, 0f))
                {
                    WarAiLog.Count(DayFeatures.WarMessages, DayFeatures.HeldBack);
                    continue;
                }
                WarAiLog.Count(DayFeatures.WarMessages, DayFeatures.SiegesShown);

                TextObject besieger = settlement.SiegeEvent?.BesiegerCamp?.LeaderParty?.Name;
                TextObject text = new TextObject("{=CWAI_WarMsgSiege}{SETTLEMENT} is under siege by {ENEMY}.");
                text.SetTextVariable("SETTLEMENT", settlement.Name);
                text.SetTextVariable("ENEMY", besieger ?? new TextObject("{=CWAI_WarMsgUnknownForce}an enemy force"));
                MBInformationManager.AddQuickInformation(text);
            }
        }

        private void AnnounceSightings(Kingdom kingdom, CoherentWarAISettings settings, float nowHours)
        {
            _sightings.Clear();
            SightingNetworkBehavior.CollectKnownSightings(
                kingdom, _sightings, MessageDebounce<string>.DefaultWindowHours, true);
            if (_sightings.Count == 0 || Campaign.Current == null)
            {
                return;
            }
            float unit = Campaign.Current.GetAverageDistanceBetweenClosestTwoTownsWithNavigationType(
                TaleWorlds.CampaignSystem.Party.MobileParty.NavigationType.Default);
            if (unit <= 0f)
            {
                return;
            }

            foreach (KnownSighting sighting in _sightings)
            {
                Settlement near = NearestRealmSettlement(kingdom, new Vec2(sighting.X, sighting.Y), unit * BorderReachFactor);
                if (near == null)
                {
                    continue;
                }
                WarAiLog.Count(DayFeatures.WarMessages, DaySummary.Decisions);
                if (!_sightingDebounce.TryAnnounce(sighting.ForceId, nowHours, sighting.Strength, settings.WarMessageMinStrength))
                {
                    WarAiLog.Count(DayFeatures.WarMessages, DayFeatures.HeldBack);
                    continue;
                }
                WarAiLog.Count(DayFeatures.WarMessages, DayFeatures.SightingsShown);

                TextObject text = new TextObject("{=CWAI_WarMsgSighting}Enemy army ({STRENGTH}) sighted near {SETTLEMENT}.");
                text.SetTextVariable("STRENGTH", (int)Math.Round(sighting.Strength));
                text.SetTextVariable("SETTLEMENT", near.Name);
                MBInformationManager.AddQuickInformation(text);
            }
        }

        private static Settlement NearestRealmSettlement(Kingdom kingdom, Vec2 at, float within)
        {
            Settlement best = null;
            float bestDistance = within;
            foreach (Settlement settlement in kingdom.Settlements)
            {
                if (!settlement.IsFortification && !settlement.IsVillage)
                {
                    continue;
                }
                float distance = at.Distance(settlement.Position.ToVec2());
                if (distance <= bestDistance)
                {
                    bestDistance = distance;
                    best = settlement;
                }
            }
            return best;
        }
    }
}
