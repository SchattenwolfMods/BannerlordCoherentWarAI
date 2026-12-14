using System;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CoherentWarAI.Models
{
    /// <summary>
    /// Border drill (slice G2), the cost side: the garrison wage of a drilling
    /// fortification carries a surcharge per drill XP, shown as its own line in the
    /// clan finances. Everything else is forwarded to the previously registered model
    /// (NavalDLC registers one too, so the BaseModel chain is mandatory).
    /// </summary>
    public class CoherentPartyWageModel : PartyWageModel
    {
        private PartyWageModel Base => BaseModel;

        public string BaseModelName => Base?.GetType().Name;

        private static readonly TextObject DrillText = new TextObject("{=CWAI_BorderDrill}Border drill");

        public override ExplainedNumber GetTotalWage(MobileParty mobileParty, TroopRoster troopRoster, bool includeDescriptions = false)
        {
            ExplainedNumber result = Base.GetTotalWage(mobileParty, troopRoster, includeDescriptions);
            try
            {
                if (mobileParty == null || !mobileParty.IsGarrison)
                {
                    return result;
                }

                int drill = CoherentBorderDrill.DrillXp(mobileParty.CurrentSettlement, out _);
                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                if (drill > 0 && settings != null)
                {
                    float surcharge = GarrisonDrillPlanner.WageSurchargeFactor(drill, settings.BorderDrillWageSharePerXp);
                    if (surcharge > 0f)
                    {
                        result.AddFactor(surcharge, DrillText);
                    }
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DrillXp.GetTotalWage", exception);
            }
            return result;
        }

        // Forwarded to the previously registered model - no behaviour of our own.
        public override int MaxWagePaymentLimit => Base.MaxWagePaymentLimit;
        public override int GetCharacterWage(CharacterObject character) => Base.GetCharacterWage(character);
        public override ExplainedNumber GetTroopRecruitmentCost(CharacterObject troop, Hero buyerHero, bool withoutItemCost = false) => Base.GetTroopRecruitmentCost(troop, buyerHero, withoutItemCost);
    }
}
