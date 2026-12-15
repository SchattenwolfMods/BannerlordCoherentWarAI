using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Border drill (slice G2), threat side: measures the threat of every fortification
    /// once a day and at session launch, so the XP model, the wage model and the defense
    /// panel all read the same number.
    ///
    /// The wage model is asked often and from many places, while
    /// <see cref="CoherentGarrisonModel.EstimateActiveThreat"/> uses a shared static buffer and
    /// a map search, so it must never run from those paths. The readers only look the value up.
    ///
    /// Nothing is persisted: the map is recomputed from live state.
    /// </summary>
    public class BorderDrillBehavior : CampaignBehaviorBase
    {
        // Published by reference swap once complete; readers never see a half-built map.
        private static Dictionary<Settlement, float> _threats = new Dictionary<Settlement, float>();

        // AI clans that can afford the drill, decided once a day so the XP and the wage of a
        // day never rest on different purses.
        private static HashSet<Clan> _payingClans = new HashSet<Clan>();

        /// <summary>Whether this AI clan could afford the drill at the last daily pass.</summary>
        public static bool IsPayingClan(Clan clan)
        {
            return clan != null && _payingClans.Contains(clan);
        }

        /// <summary>
        /// Fief threat as of the last daily pass (<see cref="PosturePlanner.FiefThreat"/> semantics),
        /// 0 when unknown. A siege counts at once: it is a plain property, not a measurement.
        /// </summary>
        public static float GetThreat(Settlement settlement)
        {
            if (settlement != null && settlement.IsUnderSiege)
            {
                return 1f;
            }
            return settlement != null && _threats.TryGetValue(settlement, out float threat) ? threat : 0f;
        }

        /// <summary>Drops the static per-campaign state. Called by <see cref="SubModule.OnGameEnd"/> and at launch.</summary>
        internal static void ResetCampaignState()
        {
            _threats = new Dictionary<Settlement, float>();
            _payingClans = new HashSet<Clan>();
        }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Recompute);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        /// <summary>Threat is derived from live state; nothing to save.</summary>
        public override void SyncData(IDataStore dataStore)
        {
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            ResetCampaignState();
            Recompute();
        }

        private static void Recompute()
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableBorderDrill || settings.BorderDrillMaxXp <= 0)
            {
                // Switched off: keep nothing, the readers fall back to 0.
                if (_threats.Count > 0 || _payingClans.Count > 0)
                {
                    ResetCampaignState();
                }
                return;
            }

            HashSet<Clan> paying = new HashSet<Clan>();
            foreach (Clan clan in Clan.All)
            {
                // Clan.Gold reads the leader's purse.
                if (clan != null && clan != Clan.PlayerClan && !clan.IsEliminated && clan.Leader != null
                    && GarrisonDrillPlanner.OwnerCanPay(false, clan.Gold, _payingClans.Contains(clan)))
                {
                    paying.Add(clan);
                }
            }
            _payingClans = paying;

            Dictionary<Settlement, float> threats = new Dictionary<Settlement, float>();
            foreach (Settlement settlement in Settlement.All)
            {
                if (!settlement.IsFortification)
                {
                    continue;
                }

                try
                {
                    bool underSiege = settlement.IsUnderSiege;
                    bool atWar = settlement.MapFaction != null && settlement.MapFaction.FactionsAtWarWith.Count > 0;
                    float active = 0f;
                    if (!underSiege && atWar)
                    {
                        active = CoherentGarrisonModel.EstimateActiveThreat(settlement, settings, null);
                    }
                    float threat = PosturePlanner.FiefThreat(underSiege, atWar, active);
                    if (threat > 0f)
                    {
                        threats[settlement] = threat;
                    }
                }
                catch (System.Exception exception)
                {
                    WarAiLog.ErrorOnce("BorderDrill.Recompute", exception);
                }
            }
            _threats = threats;
        }
    }
}
