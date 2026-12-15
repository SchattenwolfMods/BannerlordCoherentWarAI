using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// Long-term runs only, on every variant alike: keeps a campaign alive when the party AI throws.
    /// NavalDLC 1.3.7 ends the game with a NullReferenceException in GetBestInitiativeBehavior (seen on
    /// day 8.8 of the first 252-day run): for a lord at sea who wants to engage bandits it reads the
    /// faction of the closest port entrance, and that entrance is null for a map face missing in its cache.
    /// The party then simply has no initiative target in that tick, which is what the DLC itself returns
    /// for a target in foreign waters. Every catch is counted and explained in the log, so the runs also
    /// show how often it happens with and without the mod. Not part of the mod.
    /// </summary>
    internal sealed class AiCrashGuardModel : MobilePartyAIModel
    {
        private const int MaxNotes = 40;

        // The AI tick runs on a background thread; the recorder fetches the notes on the main thread.
        private static readonly ConcurrentQueue<string> Notes = new ConcurrentQueue<string>();
        private static int _caught;

        public static int Caught => Volatile.Read(ref _caught);

        public static bool TryTakeNote(out string note)
        {
            return Notes.TryDequeue(out note);
        }

        public static void Reset()
        {
            Interlocked.Exchange(ref _caught, 0);
            string ignored;
            while (Notes.TryDequeue(out ignored))
            {
            }
        }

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

        public override void GetBestInitiativeBehavior(MobileParty mobileParty, out AiBehavior bestInitiativeBehavior,
            out MobileParty bestInitiativeTargetParty, out float bestInitiativeBehaviorScore, out Vec2 averageEnemyVec)
        {
            try
            {
                BaseModel.GetBestInitiativeBehavior(mobileParty, out bestInitiativeBehavior, out bestInitiativeTargetParty,
                    out bestInitiativeBehaviorScore, out averageEnemyVec);
            }
            catch (NullReferenceException)
            {
                bestInitiativeBehavior = AiBehavior.None;
                bestInitiativeTargetParty = null;
                bestInitiativeBehaviorScore = 0f;
                averageEnemyVec = Vec2.Zero;
                if (Interlocked.Increment(ref _caught) <= MaxNotes)
                {
                    Notes.Enqueue(Explain(mobileParty));
                }
            }
        }

        /// <summary>Asks the model below NavalDLC again for the target and reports which of the suspects is null.</summary>
        private string Explain(MobileParty p)
        {
            try
            {
                Settlement ts = p.TargetSettlement;
                string text = "party=" + p.StringId + " sea=" + (p.IsCurrentlyAtSea ? 1 : 0) + " beh=" + p.DefaultBehavior
                    + " faction=" + (p.MapFaction == null ? "null" : p.MapFaction.StringId)
                    + " target_settlement=" + (ts == null ? "-" : ts.StringId)
                    + " target_settlement_faction=" + (ts == null ? "-" : ts.MapFaction == null ? "null" : ts.MapFaction.StringId);
                PropertyInfo below = typeof(MBGameModel<MobilePartyAIModel>).GetProperty("BaseModel",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var inner = below == null ? null : below.GetValue(BaseModel, null) as MobilePartyAIModel;
                if (inner == null)
                {
                    return text + " target=?";
                }

                AiBehavior behavior;
                MobileParty target;
                float score;
                Vec2 enemies;
                inner.GetBestInitiativeBehavior(p, out behavior, out target, out score, out enemies);
                if (target == null)
                {
                    return text + " target=-";
                }

                Settlement entrance = Campaign.Current.Models.MapDistanceModel
                    .GetClosestEntranceToFace(target.Position.Face, MobileParty.NavigationType.Naval).Item1;
                return text + " target=" + target.StringId + " bandit=" + (target.IsBandit ? 1 : 0)
                    + " target_sea=" + (target.IsCurrentlyAtSea ? 1 : 0) + " face=" + target.Position.Face.FaceIndex
                    + " entrance=" + (entrance == null ? "null" : entrance.StringId)
                    + " entrance_faction=" + (entrance == null || entrance.MapFaction == null ? "null" : entrance.MapFaction.StringId);
            }
            catch (Exception e)
            {
                return "party=" + p.StringId + " explain_failed=" + e.GetType().Name;
            }
        }
    }
}
