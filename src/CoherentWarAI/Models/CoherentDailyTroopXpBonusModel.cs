using System;
using CoherentWarAI.Diagnostics;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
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
                int drill = CoherentBorderDrill.DrillXp(town?.Settlement, out float gateway, out _);
                if (drill <= 0)
                {
                    return vanilla;
                }

                // Vanilla asks once per fortification per day, so this is one line a day per fief.
                Settlement settlement = town.Settlement;
                if (WarAiLog.Diagnostics)
                {
                    WarAiLog.Write("Drill", settlement.Name + " (" + settlement.MapFaction?.Name + ") +" + drill
                        + " XP, gateway " + gateway.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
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

        public override float CalculateGarrisonXpBonusMultiplier(Town town) => Base.CalculateGarrisonXpBonusMultiplier(town);
    }
}
