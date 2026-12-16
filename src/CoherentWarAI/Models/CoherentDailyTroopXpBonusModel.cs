using System;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace CoherentWarAI.Models
{
    /// <summary>
    /// Border drill (slice G2), the benefit side: fortifications facing an enemy at
    /// war train their garrison harder. The XP is added to vanilla's daily bonus.
    /// The multiplier is forwarded untouched: vanilla's garrison XP routine returns
    /// early when the bonus is not positive, so a multiplier alone would do nothing.
    /// </summary>
    public class CoherentDailyTroopXpBonusModel : DailyTroopXpBonusModel
    {
        private DailyTroopXpBonusModel Base => BaseModel;

        public string BaseModelName => Base?.GetType().Name;

        public override int CalculateDailyTroopXpBonus(Town town)
        {
            int vanilla = Base.CalculateDailyTroopXpBonus(town);
            try
            {
                int drill = CoherentBorderDrill.DrillXp(town?.Settlement, out float gateway, out float threat);
                if (drill <= 0)
                {
                    return vanilla;
                }

                // Vanilla asks once per fortification per day, so this is one line a day per fief.
                Settlement settlement = town.Settlement;
                if (WarAiLog.Diagnostics)
                {
                    LogGrant(settlement, drill, gateway, threat);
                }
                else if (WarAiLog.Summarizing)
                {
                    // The compact log counts the grants and reports them weekly.
                    WarAiLog.Digest.AddDrill(settlement.StringId, drill, gateway);
                }
                return vanilla + drill;
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DrillXp.CalculateDailyTroopXpBonus", exception);
                return vanilla;
            }
        }

        /// <summary>
        /// One line when a fief's drill is new or changed (it started, or moved between the light,
        /// firm and hard band); the days it stays in its band are only counted. Gateway and
        /// threat drift every day and do not make a change; the XP and the extra wage reach the
        /// daily summary.
        /// </summary>
        private static void LogGrant(Settlement settlement, int drill, float gateway, float threat)
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            int gold = SurchargeGold(settlement, drill, settings);
            WarAiLog.Count(DayFeatures.Drill, DayFeatures.Fiefs);
            WarAiLog.Count(DayFeatures.Drill, DayFeatures.Xp, drill);
            WarAiLog.Count(DayFeatures.Drill, DayFeatures.Gold, gold);

            string band = drill * 3 <= settings.BorderDrillMaxXp ? "light" : drill * 3 <= settings.BorderDrillMaxXp * 2 ? "firm" : "hard";
            if (!WarAiLog.IsNewDecision(DayFeatures.Drill, settlement.StringId, "drill " + band, null, out DecisionObservation seen))
            {
                return;
            }

            System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
            WarAiLog.Write("Drill", settlement.Name + " (" + settlement.MapFaction?.Name + ") +" + drill
                + " XP (" + band + "), gateway " + gateway.ToString("0.00", invariant)
                + ", threat " + threat.ToString("0.00", invariant)
                + ", about " + gold + " gold a day extra wage"
                + (seen.Verdict == DecisionVerdict.Changed ? ", was " + seen.Previous : string.Empty));
        }

        /// <summary>The wage surcharge the drill adds for this garrison, estimated from the wage below ours (0 when unknown).</summary>
        private static int SurchargeGold(Settlement settlement, int drill, CoherentWarAISettings settings)
        {
            MobileParty garrison = settlement.Town?.GarrisonParty;
            CoherentPartyWageModel wage = CoherentPartyWageModel.Instance;
            if (garrison == null || wage == null || !wage.TryBaseWage(garrison, null, out _, out float baseNumber))
            {
                return 0;
            }
            return (int)Math.Round(baseNumber * GarrisonDrillPlanner.WageSurchargeFactor(drill, settings.BorderDrillWagePerXp));
        }

        public override float CalculateGarrisonXpBonusMultiplier(Town town) => Base.CalculateGarrisonXpBonusMultiplier(town);
    }
}
