using System;
using System.Collections.Generic;
using CoherentWarAI.Behaviors;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace CoherentWarAI.UI.DefensePanel
{
    /// <summary>
    /// Reads the engine state the defense panel shows (slice G3) into an engine-free
    /// <see cref="DefensePanelSnapshot"/>. Runs when the panel opens or refreshes, not on
    /// an AI path.
    /// </summary>
    internal static class DefensePanelSnapshotBuilder
    {
        /// <summary>The snapshot, or null when the settlement is no fortification or reading it failed (logged once).</summary>
        public static DefensePanelSnapshot Build(Settlement settlement)
        {
            try
            {
                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                if (settings == null || settlement?.Town == null || !settlement.IsFortification)
                {
                    return null;
                }

                MobileParty garrisonParty = settlement.Town.GarrisonParty;
                float garrison = garrisonParty?.Party?.CalculateCurrentStrength() ?? 0f;
                float militia = settlement.MilitiaPartyComponent?.MobileParty?.Party?.EstimatedStrength ?? 0f;

                List<KnownEnemyGroup> enemies = new List<KnownEnemyGroup>();
                SightingNetworkBehavior.CollectKnownEnemiesNear(settlement, enemies);

                float ideal = CoherentGarrisonModel.VanillaIdealStrength(settlement);
                float multiplier = CoherentGarrisonModel.GetMultiplier(settlement);

                bool detachmentOut = GuardPatrolBehavior.TryGetDetachment(settlement, out _, out float hoursOut);
                int detachmentMen = detachmentOut ? GuardPatrolBehavior.TroopsOut(settlement) : 0;

                bool hasLimit = garrisonParty != null && garrisonParty.HasLimitedWage();
                int limit = hasLimit ? garrisonParty.PaymentLimit : 0;

                int drillXp = CoherentBorderDrill.DrillXp(settlement, out _, out _);
                int drillGold = 0;
                if (drillXp > 0 && garrisonParty != null)
                {
                    // Exact difference of the wage with our surcharge (TotalWage) and without it.
                    CoherentPartyWageModel wageModel = CoherentPartyWageModel.Instance;
                    drillGold = wageModel == null
                        ? 0
                        : DefensePanelPlanner.DrillGoldPerDay(garrisonParty.TotalWage, wageModel.BaseTotalWage(garrisonParty));
                }

                return new DefensePanelSnapshot
                {
                    SettlementName = settlement.Name?.ToString() ?? string.Empty,
                    ActiveThreat = CoherentGarrisonModel.EstimateActiveThreat(settlement, settings, null),
                    UnderSiege = settlement.IsUnderSiege,
                    KnownEnemies = enemies,
                    GarrisonStrength = garrison,
                    MilitiaStrength = militia,
                    VanillaIdealStrength = ideal,
                    TargetMultiplier = multiplier,
                    TargetStrength = CoherentGarrisonModel.TargetStrength(settlement),
                    HasWageLimit = hasLimit,
                    WageLimit = limit,
                    WageLimitStrength = hasLimit
                        ? DefensePanelPlanner.WageLimitStrength(limit, Campaign.Current.AverageWage)
                        : 0f,
                    DrillXp = drillXp,
                    DrillGoldPerDay = drillGold,
                    DrillWagePercent = drillXp > 0
                        ? GarrisonDrillPlanner.WageSurchargePercent(drillXp, settings.BorderDrillWagePerXp)
                        : 0,
                    PatrolEnabled = DefensePanelBehavior.IsPlayerPatrolEnabled(settlement),
                    DetachmentOut = detachmentOut,
                    DetachmentMen = detachmentMen,
                    DetachmentHours = hoursOut,
                };
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DefensePanel.BuildSnapshot", exception);
                return null;
            }
        }
    }
}
