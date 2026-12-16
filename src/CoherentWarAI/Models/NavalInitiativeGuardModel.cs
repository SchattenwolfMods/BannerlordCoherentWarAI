using System;
using System.Collections.Generic;
using System.Threading;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CoherentWarAI.Models
{
    /// <summary>
    /// Keeps the campaign alive when the War Sails party AI fails on a pirate it cannot place.
    ///
    /// NavalDLC 1.3.7 asks for the port closest to the pirates a lord at sea wants to attack and reads
    /// that port's faction without a null check. For some sea faces its distance cache knows no port, and
    /// the resulting NullReferenceException ends the game. This model wraps the one the DLC registered,
    /// passes every call on, and answers exactly that case with what the DLC itself answers for pirates
    /// in foreign waters: no initiative target. Any other exception is left alone.
    ///
    /// Only registered when the DLC's model is there to be wrapped, see <see cref="IsNeeded"/>.
    /// </summary>
    public sealed class NavalInitiativeGuardModel : MobilePartyAIModel
    {
        private const string GuardedModel = "NavalDLC.GameComponents.NavalDLCMobilePartyAIModel";

        // Party AI ticks on a background thread; the daily log line is written on the main thread.
        private static int _caught;
        private static int _reported;

        /// <summary>Crashes prevented since the campaign was loaded.</summary>
        public static int Caught => Volatile.Read(ref _caught);

        /// <summary>True when the DLC's party AI model is among the registered models.</summary>
        public static bool IsNeeded(IEnumerable<GameModel> registered)
        {
            foreach (GameModel model in registered)
            {
                if (model.GetType().FullName == GuardedModel)
                {
                    return true;
                }
            }
            return false;
        }

        public static void ResetForNewCampaign()
        {
            Interlocked.Exchange(ref _caught, 0);
            _reported = 0;
        }

        /// <summary>One line for the day that ends (to the game's own log when ours is off), or none when nothing was caught. Main thread only.</summary>
        public static void FlushDaily()
        {
            int caught = Caught;
            if (caught == _reported)
            {
                return;
            }
            string message = string.Format(
                "War Sails party AI: {0} crash(es) prevented since the last entry, {1} since loading (pirates at sea without a closest port)",
                caught - _reported, caught);
            WarAiLog.Count(DayFeatures.CrashGuard, DaySummary.Decisions, caught - _reported);
            WarAiLog.Count(DayFeatures.CrashGuard, DayFeatures.Prevented, caught - _reported);
            _reported = caught;
            if (WarAiLog.Enabled)
            {
                WarAiLog.WriteEvent("Guard", message);
            }
            else
            {
                // As with WarAiLog.ErrorOnce: a caught crash is never invisible.
                Debug.Print("[CoherentWarAI] [Guard] " + message);
            }
        }

        public override void GetBestInitiativeBehavior(MobileParty mobileParty, out AiBehavior bestInitiativeBehavior,
            out MobileParty bestInitiativeTargetParty, out float bestInitiativeBehaviorScore, out Vec2 averageEnemyVec)
        {
            // Locals with a start value: the wrapped model fills them before it fails, and what it had
            // decided by then is how the filter below recognises the case.
            AiBehavior behavior = AiBehavior.None;
            MobileParty target = null;
            float score = 0f;
            Vec2 enemyVec = Vec2.Zero;
            try
            {
                BaseModel.GetBestInitiativeBehavior(mobileParty, out behavior, out target, out score, out enemyVec);
            }
            catch (NullReferenceException) when (IsPirateWithoutPort(mobileParty, behavior, target))
            {
                Interlocked.Increment(ref _caught);
                behavior = AiBehavior.None;
                target = null;
                score = 0f;
            }

            bestInitiativeBehavior = behavior;
            bestInitiativeTargetParty = target;
            bestInitiativeBehaviorScore = score;
            averageEnemyVec = enemyVec;
        }

        private static bool IsPirateWithoutPort(MobileParty party, AiBehavior behavior, MobileParty target)
        {
            return CoherentWarAISettings.Current.EnableNavalCrashGuard
                && behavior == AiBehavior.EngageParty
                && target != null && target.IsBandit
                && party.IsLordParty && party.IsCurrentlyAtSea
                && ClosestPort(target) == null;
        }

        private static Settlement ClosestPort(MobileParty target)
        {
            return Campaign.Current.Models.MapDistanceModel
                .GetClosestEntranceToFace(target.Position.Face, MobileParty.NavigationType.Naval).Item1;
        }

        // Everything below only passes the call on.

        public override float AiCheckInterval => BaseModel.AiCheckInterval;

        public override float FleeToNearbyPartyRadius => BaseModel.FleeToNearbyPartyRadius;

        public override float FleeToNearbySettlementRadius => BaseModel.FleeToNearbySettlementRadius;

        public override float HideoutPatrolDistanceAsDays => BaseModel.HideoutPatrolDistanceAsDays;

        public override float FortificationPatrolDistanceAsDays => BaseModel.FortificationPatrolDistanceAsDays;

        public override float FortificationPortPatrolDistanceAsDays => BaseModel.FortificationPortPatrolDistanceAsDays;

        public override float VillagePatrolDistanceAsDays => BaseModel.VillagePatrolDistanceAsDays;

        public override float SettlementDefendingNearbyPartyCheckRadius => BaseModel.SettlementDefendingNearbyPartyCheckRadius;

        public override float SettlementDefendingWaitingPositionRadius => BaseModel.SettlementDefendingWaitingPositionRadius;

        public override float NeededFoodsInDaysThresholdForSiege => BaseModel.NeededFoodsInDaysThresholdForSiege;

        public override float NeededFoodsInDaysThresholdForRaid => BaseModel.NeededFoodsInDaysThresholdForRaid;

        public override bool ShouldConsiderAvoiding(MobileParty party, MobileParty targetParty)
        {
            return BaseModel.ShouldConsiderAvoiding(party, targetParty);
        }

        public override bool ShouldConsiderAttacking(MobileParty party, MobileParty targetParty)
        {
            return BaseModel.ShouldConsiderAttacking(party, targetParty);
        }

        public override float GetPatrolRadius(MobileParty mobileParty, CampaignVec2 patrolPoint)
        {
            return BaseModel.GetPatrolRadius(mobileParty, patrolPoint);
        }

        public override float GetSettlementNearbyThreatAndAllyCheckRadius(Settlement settlement, bool isPort)
        {
            return BaseModel.GetSettlementNearbyThreatAndAllyCheckRadius(settlement, isPort);
        }

        public override bool ShouldPartyCheckInitiativeBehavior(MobileParty mobileParty)
        {
            return BaseModel.ShouldPartyCheckInitiativeBehavior(mobileParty);
        }
    }
}
