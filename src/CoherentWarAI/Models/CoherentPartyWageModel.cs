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
    /// fortification carries a surcharge per drill XP. The surcharge is really paid (vanilla's
    /// clan finance reads the int <c>TotalWage</c>, which includes it) and itemized as a
    /// "Border drill" line in <c>TotalWageExplained</c>; vanilla shows that explanation only
    /// for the main party, so for a garrison the line is visible in the defense panel. Everything else is forwarded to the previously registered model
    /// (NavalDLC registers one too, so the BaseModel chain is mandatory).
    /// </summary>
    public class CoherentPartyWageModel : PartyWageModel
    {
        private PartyWageModel Base => BaseModel;

        public string BaseModelName => Base?.GetType().Name;

        /// <summary>The wage model registered last in the running campaign (null before it exists).</summary>
        internal static CoherentPartyWageModel Instance { get; private set; }

        /// <summary>Drops the finished campaign's model and its base chain at game end (T-0183).</summary>
        internal static void ResetCampaignState()
        {
            Instance = null;
        }

        public CoherentPartyWageModel()
        {
            Instance = this;
        }

        /// <summary>
        /// Total wage of the party from the model below ours, i.e. without our surcharge. Never
        /// goes through <c>TotalWage</c>, so the drill check can use it without recursion.
        /// </summary>
        internal int BaseTotalWage(MobileParty party)
        {
            return Base == null || party?.MemberRoster == null ? 0 : (int)Base.GetTotalWage(party, party.MemberRoster).ResultNumber;
        }

        /// <summary>
        /// Result and BaseNumber of the wage below ours for <paramref name="roster"/> (the party's own
        /// roster when null); false when there is no base model or roster.
        /// </summary>
        internal bool TryBaseWage(MobileParty party, TroopRoster roster, out float result, out float baseNumber)
        {
            result = 0f;
            baseNumber = 0f;
            roster = roster ?? party?.MemberRoster;
            if (Base == null || party == null || roster == null)
            {
                return false;
            }
            ExplainedNumber wage = Base.GetTotalWage(party, roster);
            result = wage.ResultNumber;
            baseNumber = wage.BaseNumber;
            return true;
        }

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

                int drill = CoherentBorderDrill.DrillXp(mobileParty.CurrentSettlement, out _, out _, troopRoster);
                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                if (drill > 0 && settings != null)
                {
                    float surcharge = GarrisonDrillPlanner.WageSurchargeFactor(drill, settings.BorderDrillWagePerXp);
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
