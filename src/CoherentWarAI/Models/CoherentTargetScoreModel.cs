using System;
using CoherentWarAI.Behaviors;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace CoherentWarAI.Models
{
    /// <summary>
    /// Slice A - de-greeds vanilla target selection. Subclasses the vanilla model
    /// and post-multiplies its score by two neutral-by-default factors (overkill
    /// damping and front coherence). We never decompose or reimplement the vanilla
    /// scoring, so all vanilla naval/siege/value logic (and its hard zero-gates)
    /// stays intact - if base returns 0 we return 0.
    ///
    /// Only offensive missions (siege/raid) get these weights; defensive scoring is
    /// left to vanilla.
    ///
    /// On top, every mission honors the party's war posture
    /// (<see cref="WarPostureBehavior.GetPosture"/>, rules in <see cref="PostureScoring"/>).
    /// Game v1.4.8 applied the posture itself through the party objective; v1.5.7
    /// removed that, so the skip and the score factors are restored here.
    /// </summary>
    public class CoherentTargetScoreModel : TargetScoreCalculatingModel
    {
        private readonly CommitmentStore _commitments = new CommitmentStore();

        // BaseModel is the previously registered model of this type (NavalDLC's when the DLC is
        // loaded after us in the chain, vanilla's Default* otherwise). It is a protected member
        // inherited via MBGameModel<T>, so it must be accessed unqualified (CS1540 otherwise).
        private TargetScoreCalculatingModel Base => BaseModel;

        public string BaseModelName => Base?.GetType().Name;

        // Only caller in v1.5.7: AiMilitaryBehavior's target search, which is where
        // v1.4.8 applied the posture's skip and 1.2/0.8 factor. (The default model's
        // CurrentObjectiveValue calls its own GetTargetScoreForFaction, not this one;
        // the posture reaches that path through CurrentObjectiveValue below.)
        // Crash guard: an exception in our own logic must not take the campaign
        // down. The previous model's answer is returned instead and the cause is
        // logged once ([Error], see WarAiLog.ErrorOnce). The previous model is
        // asked outside the guards, so an exception of its own propagates as it
        // would without this mod and is not reported as ours.
        public override float GetTargetScoreForFaction(Settlement targetSettlement, Army.ArmyTypes missionType, MobileParty mobileParty, float ourStrength)
        {
            float postureFactor;
            try
            {
                Posture posture = WarPostureBehavior.GetPosture(mobileParty);
                PostureMission mission = ToPostureMission(missionType);
                if (PostureScoring.ExcludesMission(posture, mission))
                {
                    // v1.4.8 never rated these at all, so neither is the base model asked.
                    //
                    // Not 0: the party AI starts its best-score search at -1 and keeps the
                    // first entry strictly above it, so a 0 would still be chosen (and
                    // carried out) when nothing scores higher. AiMilitaryBehavior multiplies
                    // this by its distance, cohesion, party-size and food factors (all >= 0,
                    // possibly 0) and only ever compares the result; negative infinity
                    // times those is -infinity or NaN, and neither is greater than -1.
                    //
                    // This deliberately breaks vanilla's contract that a target score is
                    // >= 0. A third-party model wrapping this one that clamps, sums or
                    // rescales the result must treat -infinity as "excluded", not as a
                    // number - clamping it to 0 would undo the exclusion.
                    return PostureScoring.ExcludedMissionScore;
                }
                postureFactor = PostureScoring.TargetScoreFactor(posture, mission);
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("TargetScore.GetTargetScoreForFaction", exception);
                return Base.GetTargetScoreForFaction(targetSettlement, missionType, mobileParty, ourStrength);
            }

            float baseScore = Base.GetTargetScoreForFaction(targetSettlement, missionType, mobileParty, ourStrength);
            try
            {
                return AdjustScore(targetSettlement, missionType, mobileParty, ourStrength, baseScore, postureFactor);
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("TargetScore.GetTargetScoreForFaction", exception);
                return baseScore;
            }
        }

        private float AdjustScore(Settlement targetSettlement, Army.ArmyTypes missionType, MobileParty mobileParty, float ourStrength,
            float baseScore, float postureFactor)
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null)
            {
                return baseScore;
            }

            // Only touch offensive target picking; leave defense to vanilla.
            bool isOffensive = missionType == Army.ArmyTypes.Besieger || missionType == Army.ArmyTypes.Raider;

            if (baseScore <= 0f)
            {
                // Vanilla just declared this target impossible. That verdict flips
                // the moment defenders change - which is what makes lords dither in
                // front of a castle. Hold a recent commitment instead of dropping it.
                return isOffensive
                    ? HoldCommitmentIfReasonable(targetSettlement, missionType, mobileParty, ourStrength, settings) * postureFactor
                    : baseScore;
            }

            if (!isOffensive)
            {
                return baseScore * postureFactor;
            }

            WeightToggles toggles = BuildToggles(settings, targetSettlement, mobileParty);
            ScoreInputs inputs = GatherInputs(targetSettlement, mobileParty, ourStrength, toggles, settings);
            ScoreWeights weights = ScoreComposer.Compose(inputs, toggles, BuildTuning(settings, mobileParty.MapFaction));

            RecordDiagnostics(weights, inputs, toggles, mobileParty.MapFaction, ourStrength);

            float score = baseScore * weights.Combined;

            // Off by default: this runs hundreds of times per game hour.
            if (WarAiLog.VerboseScoring)
            {
                WarAiLog.Write("Score", string.Format(
                    "{0} -> {1} ({2}): vanilla {3:F1} x overkill {4:F2} x front {5:F2} x coord {6:F2} "
                    + "x strategy {7:F2} x exposure {8:F2} x knowledge {9:F2} (last seen {10}) x posture {11:F2} = {12:F1}",
                    mobileParty.LeaderHero?.Name, targetSettlement.Name, missionType,
                    baseScore, weights.Overkill, weights.Front, weights.Coordination, weights.Strategy,
                    weights.Exposure, weights.Knowledge,
                    inputs.TargetBordersOurLand ? "borders us"
                        : inputs.HoursSinceObserved < 0f ? "never"
                        : string.Format("{0:F0}h ago", inputs.HoursSinceObserved),
                    postureFactor, score * postureFactor));
            }

            // Remember the assessment of the target this lord is actually pursuing.
            //
            // Only that one: a party rates dozens of candidates every tick, and the
            // store holds one entry per party, so remembering every candidate meant
            // the entry was overwritten constantly and almost never described the
            // target that later dropped to zero. That is why the hysteresis never
            // fired in a full playtest despite being enabled throughout.
            //
            // Remembered without the posture factor: a held score gets today's
            // factor when it is returned, so it is never applied twice.
            if (settings.EnableCommitmentHysteresis && IsPursuing(mobileParty, targetSettlement))
            {
                _commitments.Remember(mobileParty, targetSettlement, missionType, score);
            }
            return score * postureFactor;
        }

        private static PostureMission ToPostureMission(Army.ArmyTypes missionType)
        {
            switch (missionType)
            {
                case Army.ArmyTypes.Besieger:
                    return PostureMission.Besieger;
                case Army.ArmyTypes.Raider:
                    return PostureMission.Raider;
                case Army.ArmyTypes.Defender:
                    return PostureMission.Defender;
                default:
                    return PostureMission.Other;
            }
        }

        /// <summary>
        /// The value of the objective a party already pursues, scaled by its posture.
        /// v1.4.8's default model derived this value from its own target score, which
        /// carried the posture's 1.2; v1.5.7's no longer does, and its internal call
        /// bypasses <see cref="GetTargetScoreForFaction"/>, so the factor is restored
        /// here - the model's factor only, as before.
        /// </summary>
        public override float CurrentObjectiveValue(MobileParty mobileParty)
        {
            float value = Base.CurrentObjectiveValue(mobileParty);
            try
            {
                Posture posture = WarPostureBehavior.GetPosture(mobileParty);
                if (value <= 0f || posture == Posture.Neutral)
                {
                    return value;
                }
                return value * PostureScoring.ObjectiveValueFactor(posture, ToPostureMission(mobileParty.DefaultBehavior));
            }
            catch (Exception exception)
            {
                // Crash guard, see GetTargetScoreForFaction.
                WarAiLog.ErrorOnce("TargetScore.CurrentObjectiveValue", exception);
                return value;
            }
        }

        // The same mission mapping the default model's CurrentObjectiveValue uses.
        private static PostureMission ToPostureMission(AiBehavior behavior)
        {
            switch (behavior)
            {
                case AiBehavior.BesiegeSettlement:
                    return PostureMission.Besieger;
                case AiBehavior.RaidSettlement:
                    return PostureMission.Raider;
                case AiBehavior.DefendSettlement:
                    return PostureMission.Defender;
                default:
                    return PostureMission.Other;
            }
        }

        /// <summary>
        /// Keeps a lord on a target vanilla has momentarily written off, as long as
        /// the situation has not genuinely deteriorated. Returns 0 (vanilla's own
        /// verdict) when there is no commitment worth holding.
        ///
        /// Two guards stop this from becoming suicide: the remembered rating decays
        /// to nothing over time, and once the commitment is no longer fresh the
        /// strength ratio must still clear the abandon threshold.
        /// </summary>
        private float HoldCommitmentIfReasonable(Settlement targetSettlement, Army.ArmyTypes missionType, MobileParty mobileParty, float ourStrength, CoherentWarAISettings settings)
        {
            if (!settings.EnableCommitmentHysteresis || targetSettlement == null || mobileParty == null)
            {
                return 0f;
            }

            bool pursuing = IsPursuing(mobileParty, targetSettlement);

            if (!_commitments.TryGet(mobileParty, targetSettlement, missionType,
                    out float lastScore, out float hoursSinceSeen, out float hoursSinceCommitted))
            {
                WarAiStats.RecordRejectedTarget(pursuing, hadMemory: false, memoryStale: false, oddsTooBad: false);
                return 0f;
            }

            float retention = EngagementHysteresis.RetentionFactor(hoursSinceSeen, settings.RetentionDecayHours);
            if (retention <= 0f)
            {
                WarAiStats.RecordRejectedTarget(pursuing, hadMemory: true, memoryStale: true, oddsTooBad: false);
                return 0f;
            }

            // A fresh commitment tolerates defenders flickering in and out, but even
            // then an outright collapse of our own force ends it - the window must
            // never march a shattered party to its death.
            float ratio = EngagementHysteresis.StrengthRatio(ourStrength, EstimateDefenderStrength(targetSettlement));
            bool isFresh = EngagementHysteresis.IsWithinCommitmentWindow(hoursSinceCommitted, settings.MinCommitmentHours);
            float threshold = EngagementHysteresis.ThresholdForCommitment(isFresh, settings.AbandonRatio, settings.CollapseRatio);

            if (!EngagementHysteresis.ShouldPursue(ratio, committed: true, settings.EngageRatio, threshold))
            {
                WarAiStats.RecordRejectedTarget(pursuing, hadMemory: true, memoryStale: false, oddsTooBad: true);
                return 0f;
            }

            // Scale by how the odds actually stand now, so a held target cannot
            // outrank freshly rated ones on a stale, rosier assessment.
            float held = lastScore * retention * EngagementHysteresis.OddsFactor(ratio, settings.EngageRatio);

            // This is the flip-flop being prevented: vanilla just wrote the target
            // off, and we are keeping the lord on it. Worth seeing in the log.
            WarAiStats.RecordHysteresisHold();
            WarAiLog.WriteEvent("Hysteresis", string.Format(
                "{0} holds {1} ({2}) - vanilla would abort; ratio {3:F2}, {4} commitment, score {5:F1}",
                mobileParty.LeaderHero?.Name, targetSettlement.Name, missionType,
                ratio, isFresh ? "fresh" : "matured", held));

            return held;
        }

        /// <summary>
        /// Which weights apply to this call. Settings decide, but so does whether
        /// the data a weight needs exists at all - a weight with nothing to work
        /// from is switched off here rather than defended against later.
        /// </summary>
        private static WeightToggles BuildToggles(CoherentWarAISettings settings, Settlement targetSettlement, MobileParty mobileParty)
        {
            bool factionsKnown = mobileParty.MapFaction != null && targetSettlement.MapFaction != null;

            return new WeightToggles
            {
                CountNearbyDefenders = settings.CountNearbyDefenders,
                DeGreedTargets = settings.EnableTargetDeGreed,
                Coordination = settings.EnableCoordination,
                EnemyFocus = settings.EnableEnemyFocus && factionsKnown,
                Holdability = settings.EnableHoldability && mobileParty.MapFaction != null,
                CommitmentStickiness = settings.EnableCommitmentHysteresis,
                ExploitDistraction = settings.EnableDistractionExploit
                    && settings.EnableSightingNetwork
                    && factionsKnown,
                // Same genuine dependency as above: without scouting there is no
                // notion of what a realm has or has not seen.
                RequireKnowledge = settings.EnableKnowledgeWeight
                    && settings.EnableSightingNetwork
                    && factionsKnown
            };
        }

        /// <summary>
        /// Reads from the game only what the enabled weights actually need. Each
        /// gather is guarded by the toggles' own derived properties, so a weight
        /// cannot end up reading a value nobody computed.
        /// </summary>
        private static ScoreInputs GatherInputs(Settlement targetSettlement, MobileParty mobileParty, float ourStrength, WeightToggles toggles, CoherentWarAISettings settings)
        {
            ScoreInputs inputs = new ScoreInputs { AttackerStrength = ourStrength };

            if (toggles.NeedsDefenderStrength)
            {
                inputs.DefenderStrength = EstimateDefenderStrength(targetSettlement);
            }

            if (toggles.CountNearbyDefenders)
            {
                inputs.AvailableDefence = EstimateAvailableDefence(targetSettlement, mobileParty, inputs.DefenderStrength);
            }

            if (toggles.NeedsFrontNeighbours)
            {
                CountFrontNeighbors(targetSettlement, mobileParty, out int ownedByUs, out int notOwnedByTarget);
                inputs.FrontOwnedByUs = ownedByUs;
                inputs.FrontNotOwnedByTarget = notOwnedByTarget;
            }

            if (toggles.NeedsPursuitState)
            {
                inputs.IsPursuingTarget = WarCoordinatorBehavior.GetCommittedTarget(mobileParty) == targetSettlement
                    || IsPursuing(mobileParty, targetSettlement);
            }

            if (toggles.Coordination)
            {
                inputs.CommittedStrength = WarCoordinatorBehavior.GetCommittedStrengthExcluding(targetSettlement, mobileParty);
            }

            if (toggles.EnemyFocus)
            {
                IFaction ourFaction = mobileParty.MapFaction;
                IFaction targetFaction = targetSettlement.MapFaction;
                inputs.IsPrimaryEnemy = WarCoordinatorBehavior.IsPrimaryEnemy(ourFaction, targetFaction);

                // Vanilla records a per-war priority but only applies it when the
                // party's faction leader is the player. This guard is exactly
                // vanilla's own gate, so the player's kingdom keeps vanilla
                // behaviour and the term is never counted twice.
                if (ourFaction.Leader != Hero.MainHero)
                {
                    StanceLink stance = ourFaction.GetStanceWith(targetFaction);
                    if (stance != null)
                    {
                        inputs.StancePriority = stance.BehaviorPriority;
                    }
                }
            }

            if (toggles.ExploitDistraction)
            {
                // Only what our own scouts have reported. Reading the enemy's true
                // commitment would hand back exactly the omniscience the sighting
                // network exists to remove - a realm cannot exploit an opening it
                // has not noticed.
                inputs.EnemyDistraction = SightingNetworkBehavior.BelievedDistraction(
                    mobileParty.MapFaction, targetSettlement.MapFaction);
            }

            if (toggles.RequireKnowledge)
            {
                inputs.HoursSinceObserved = SightingNetworkBehavior.HoursSinceObserved(
                    mobileParty.MapFaction, targetSettlement);

                // A frontier is watched continuously by the people living along it,
                // so a neighbouring fief needs no scouting party to be known.
                IFaction ourFaction = mobileParty.MapFaction;
                foreach (Settlement neighbor in SettlementNeighbors.Of(targetSettlement))
                {
                    if (neighbor.MapFaction == ourFaction)
                    {
                        inputs.TargetBordersOurLand = true;
                        break;
                    }
                }
            }

            if (toggles.NeedsHoldabilityNeighbours)
            {
                CountHoldabilityNeighbors(targetSettlement, mobileParty.MapFaction,
                    out int wouldBeOurs, out int wouldStayForeign);
                inputs.HoldabilityFriendlyNeighbours = wouldBeOurs;
                inputs.HoldabilityHostileNeighbours = wouldStayForeign;
            }

            return inputs;
        }

        /// <summary>
        /// Tuning values as the composer wants them. The overkill onset is resolved
        /// here because it depends on what the campaign has looked like so far.
        /// </summary>
        private static ScoreTuning BuildTuning(CoherentWarAISettings settings, IFaction ourFaction)
        {
            return new ScoreTuning
            {
                OverkillOnset = TargetWeights.AdaptiveOnset(settings.OverkillOnset, WarAiStats.TypicalRatioFor(ourFaction)),
                OverkillMinFactor = settings.OverkillMinFactor,
                OverkillSpan = settings.OverkillSpan,
                FrontFloor = settings.FrontFloor,
                FrontGain = settings.FrontGain,
                RequiredMargin = settings.RequiredMargin,
                SaturationSuppression = settings.SaturationSuppression,
                NeglectBonus = settings.NeglectBonus,
                PrimaryEnemyBoost = settings.PrimaryEnemyBoost,
                SecondaryEnemyDamp = settings.SecondaryEnemyDamp,
                ConsolidationBonus = settings.ConsolidationBonus,
                SalientPenalty = settings.SalientPenalty,
                PursuitStickiness = settings.PursuitStickiness,
                MinimumWeightFloor = settings.MinimumWeightFloor,
                DistractionOnset = settings.DistractionOnset,
                DistractionExposureBonus = settings.DistractionExposureBonus,
                KnowledgeLifetimeHours = settings.KnowledgeLifetimeHours,
                UnknownPenalty = settings.UnknownTargetPenalty
            };
        }

        private static void RecordDiagnostics(ScoreWeights weights, ScoreInputs inputs, WeightToggles toggles, IFaction ourFaction, float ourStrength)
        {
            if (toggles.CountNearbyDefenders && weights.Visibility < 1f)
            {
                WarAiStats.RecordDefenceCorrection();
            }
            if (toggles.DeGreedTargets)
            {
                WarAiStats.ObserveStrengthRatio(ourFaction, ourStrength, inputs.DefenderStrength);
            }
            if (toggles.Holdability)
            {
                WarAiStats.RecordHoldability(weights.HoldabilityBias);
            }
            if (toggles.CommitmentStickiness && inputs.IsPursuingTarget)
            {
                WarAiStats.RecordPursuitHeld();
            }
            if (toggles.ExploitDistraction)
            {
                WarAiStats.RecordExposure(weights.Exposure);
            }
            if (toggles.RequireKnowledge)
            {
                WarAiStats.RecordKnowledge(weights.Knowledge);
            }

            WarAiStats.RecordScore(weights.Overkill, weights.Front, weights.Coordination,
                weights.Strategy, weights.WasFloored);
        }

        /// <summary>
        /// Whether this lord is already heading for this settlement, as opposed to
        /// merely rating it among the dozens he considers each tick.
        /// </summary>
        private static bool IsPursuing(MobileParty mobileParty, Settlement targetSettlement)
        {
            return mobileParty.BesiegedSettlement == targetSettlement
                || mobileParty.TargetSettlement == targetSettlement;
        }

        /// <summary>
        /// Who would surround this settlement once we held it.
        ///
        /// Deliberately a separate count from the front-coherence one: that ignores
        /// neighbours belonging to the target's own faction, because they are not
        /// contested ground. For holdability they are the whole point - a fief deep
        /// inside enemy land, ringed by that same enemy's castles, is the textbook
        /// salient, and the front-coherence count sees it as having no neighbours at
        /// all. Here anything not ours would stay foreign.
        ///
        /// Neighbours belonging to factions we are at peace with are not counted as
        /// hostile; a quiet neighbour is not a threatened border.
        /// </summary>
        private static void CountHoldabilityNeighbors(Settlement targetSettlement, IFaction ourFaction, out int wouldBeOurs, out int wouldStayForeign)
        {
            wouldBeOurs = 0;
            wouldStayForeign = 0;

            foreach (Settlement neighbor in SettlementNeighbors.Of(targetSettlement))
            {
                IFaction neighborFaction = neighbor.MapFaction;
                if (neighborFaction == null)
                {
                    continue;
                }

                if (neighborFaction == ourFaction)
                {
                    wouldBeOurs++;
                }
                else if (neighborFaction.IsAtWarWith(ourFaction))
                {
                    wouldStayForeign++;
                }
            }
        }

        /// <summary>
        /// Draws defending lords to the gates of the realm.
        ///
        /// This is the score vanilla uses to choose where a party sits and watches.
        /// Left alone it spreads lords by local threat and ownership, which means
        /// they end up wherever the last alarm came from rather than where an
        /// invader must actually pass. Weighting it by how much of the realm lies
        /// behind a settlement puts them on the approaches instead.
        /// </summary>
        public override float CalculateDefensivePatrollingScoreForSettlement(Settlement settlement, bool isTargetingPort, MobileParty mobileParty)
        {
            float baseScore = Base.CalculateDefensivePatrollingScoreForSettlement(settlement, isTargetingPort, mobileParty);
            try
            {
                return DefensivePatrollingScore(settlement, mobileParty, baseScore);
            }
            catch (Exception exception)
            {
                // Crash guard, see GetTargetScoreForFaction.
                WarAiLog.ErrorOnce("TargetScore.CalculateDefensivePatrollingScoreForSettlement", exception);
                return baseScore;
            }
        }

        private float DefensivePatrollingScore(Settlement settlement, MobileParty mobileParty, float baseScore)
        {

            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (baseScore <= 0f || settings == null || !settings.EnableGatewayDefense)
            {
                return baseScore;
            }

            // Only our own gates are worth standing at.
            if (settlement?.MapFaction == null || mobileParty?.MapFaction == null
                || settlement.MapFaction != mobileParty.MapFaction)
            {
                return baseScore;
            }

            // Somewhere already under attack is handled by the defence scoring, which
            // competes for the same decision. Boosting a quiet gate here could
            // outrank a burning town, which would be the opposite of the intent:
            // this is about standing watch before trouble, not instead of answering it.
            if (settlement.IsUnderSiege || settlement.Party?.MapEvent != null)
            {
                return baseScore;
            }

            // Same fallback the garrison model uses: when the route analysis is
            // switched off, fall back to counting neighbours rather than silently
            // degrading this feature to nothing behind an unrelated setting.
            float gateway;
            if (ChokepointMapBehavior.HasComputedScores)
            {
                gateway = ChokepointMapBehavior.GetGatewayScore(settlement);
            }
            else
            {
                // Counted here rather than via CountFrontNeighbors: that one is
                // written for rating an ENEMY settlement, so it only counts
                // neighbours not belonging to the target's faction. This settlement
                // is ours, which means that filter excludes precisely our own
                // neighbours - it would return zero every time and the fallback
                // would silently do nothing.
                int foreign = 0;
                int friendly = 0;
                foreach (Settlement neighbor in SettlementNeighbors.Of(settlement))
                {
                    IFaction neighborFaction = neighbor.MapFaction;
                    if (neighborFaction == null)
                    {
                        continue;
                    }
                    if (neighborFaction == settlement.MapFaction)
                    {
                        friendly++;
                    }
                    else
                    {
                        foreign++;
                    }
                }

                gateway = GarrisonPlanner.ChokepointScore(foreign, friendly, settings.ChokepointSaturation);
            }

            // Word of an enemy force reported near here. Applied alongside the gate
            // weighting rather than instead of it: a gate is where you stand by
            // default, a report is where you go when something is actually coming.
            float urgency = 1f;
            if (settings.EnableSightingNetwork)
            {
                float reported = SightingNetworkBehavior.ReportedThreatAt(settlement);
                if (reported > 0f)
                {
                    urgency = SightingNetwork.DefensiveUrgency(
                        reported, settings.SightingTypicalThreat, settings.SightingMaxUrgency);
                }
            }

            if (gateway <= 0f)
            {
                return urgency > 1f ? baseScore * urgency : baseScore;
            }

            WarAiStats.RecordGatewayDefence();
            return baseScore * ClaimPlanner.GatewayDefenseBias(gateway, settings.GatewayDefenseGain) * urgency;
        }

        /// <summary>
        /// Local defender strength estimate: garrison, militia, and lord parties of
        /// the owning faction present at the settlement.
        ///
        /// Close to vanilla's own figure but not identical - vanilla counts any
        /// aggressive party present regardless of allegiance, which credits a target
        /// with allied visitors and passing third parties. This counts only who
        /// defenders. Used to decide when extra attacker strength is pure overkill.
        /// </summary>
        /// <summary>
        /// Everyone who could realistically fight for this settlement - those inside
        /// it and any friendly force close enough to intervene - counted at full
        /// weight, including the player.
        ///
        /// Vanilla counts only who is inside, and discounts the player even then.
        /// A lord standing outside the gate is no less able to defend the place, so
        /// leaving him out is what makes an attacker's judgement lurch when the
        /// player rides in or out.
        /// </summary>
        private static float EstimateAvailableDefence(Settlement targetSettlement, MobileParty scoringParty, float countedInside)
        {
            IFaction defenderFaction = targetSettlement.MapFaction;
            if (defenderFaction == null)
            {
                return countedInside;
            }

            // Close enough to reach the walls before an assault is decided.
            float radius = Campaign.Current.Models.EncounterModel.GetEncounterJoiningRadius * 3f;
            if (radius <= 0f)
            {
                return countedInside;
            }

            // Skip the spatial query for targets this lord could not reach soon
            // anyway - vanilla gates its own relief search the same way, and without
            // it every candidate settlement triggers a scan on the hot path.
            float reach = Campaign.Current.GetAverageDistanceBetweenClosestTwoTownsWithNavigationType(
                MobileParty.NavigationType.All) * 3f;
            if (reach > 0f && targetSettlement.Position.Distance(scoringParty.Position) > reach)
            {
                return countedInside;
            }

            float nearby = 0f;
            LocatableSearchData<MobileParty> data = MobileParty.StartFindingLocatablesAroundPosition(
                targetSettlement.GatePosition.ToVec2(), radius);

            for (MobileParty party = MobileParty.FindNextLocatable(ref data);
                 party != null;
                 party = MobileParty.FindNextLocatable(ref data))
            {
                // Those inside are already counted; garrison and militia cannot leave.
                if (party?.Party == null || party.CurrentSettlement == targetSettlement)
                {
                    continue;
                }
                if (party.IsGarrison || party.IsMilitia || party.IsCaravan || party.IsVillager)
                {
                    continue;
                }
                if (party.MapFaction != defenderFaction || party.Aggressiveness <= 0.01f)
                {
                    continue;
                }
                // Near is not the same as available: a party holding a siege line or
                // locked in a battle cannot come to this settlement's aid.
                if (WarCoordinatorBehavior.IsTiedDown(party))
                {
                    continue;
                }

                nearby += party.Party.EstimatedStrength;
            }

            return countedInside + nearby;
        }

        private static float EstimateDefenderStrength(Settlement targetSettlement)
        {
            float total = 0f;
            IFaction defenderFaction = targetSettlement.MapFaction;
            foreach (MobileParty party in targetSettlement.Parties)
            {
                if (party?.Party == null)
                {
                    continue;
                }

                // Garrison and militia are settlement-bound defenders. Any other
                // party present only counts if it actually belongs to the defending
                // faction - not allied escorts, passing caravans, or third-faction
                // parties that merely happen to be here. (0.01 mirrors vanilla's
                // aggressiveness cutoff for "is this a fighting party".)
                bool isDefender = party.IsGarrison
                    || party.IsMilitia
                    || (party.Aggressiveness > 0.01f && party.MapFaction == defenderFaction);
                if (isDefender)
                {
                    total += party.Party.EstimatedStrength;
                }
            }
            return total;
        }

        /// <summary>
        /// Counts the target's neighbouring fortifications not owned by the target's
        /// faction (the contested front) and how many of those we own, so a fief on
        /// our own front out-scores a distant soft target.
        /// </summary>
        private static void CountFrontNeighbors(Settlement targetSettlement, MobileParty mobileParty, out int ownedByUs, out int notOwnedByTarget)
        {
            ownedByUs = 0;
            notOwnedByTarget = 0;

            IFaction targetFaction = targetSettlement.MapFaction;
            IFaction ourFaction = mobileParty.MapFaction;

            foreach (Settlement neighbor in SettlementNeighbors.Of(targetSettlement))
            {
                IFaction neighborFaction = neighbor.MapFaction;
                if (neighborFaction != targetFaction)
                {
                    notOwnedByTarget++;
                    if (neighborFaction == ourFaction)
                    {
                        ownedByUs++;
                    }
                }
            }
        }

        // Forwarded to the previously registered model - no behaviour of our own.
        public override float TravelingToAssignmentFactor => Base.TravelingToAssignmentFactor;
        public override float BesiegingFactor => Base.BesiegingFactor;
        public override float AssaultingTownFactor => Base.AssaultingTownFactor;
        public override float RaidingFactor => Base.RaidingFactor;
        public override float DefendingFactor => Base.DefendingFactor;
        public override float GetDefensivePatrollingFactor(bool isNavalPatrolling) => Base.GetDefensivePatrollingFactor(isNavalPatrolling);
        public override float GetOffensivePatrollingFactor(bool isNavalPatrolling) => Base.GetOffensivePatrollingFactor(isNavalPatrolling);
        public override float CalculateOffensivePatrollingScoreForSettlement(Settlement settlement, bool isTargetingPort, MobileParty mobileParty) => Base.CalculateOffensivePatrollingScoreForSettlement(settlement, isTargetingPort, mobileParty);
    }
}
