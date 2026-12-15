using System.Collections.Generic;
using CoherentWarAI.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;

namespace CoherentWarAI.Diagnostics
{
    /// <summary>
    /// Counts how often each weight actually changed a decision, and by how much.
    ///
    /// Target scoring runs hundreds of times per game hour, so logging every
    /// decision buries the file. Counting them instead costs nothing and answers
    /// the question that matters when tuning: is this weight doing anything, and is
    /// it doing too much? A feature that never fires is dead weight; one that fires
    /// on every single target is probably mistuned.
    ///
    /// Reset and reported once a day.
    /// </summary>
    public static class WarAiStats
    {
        private static int _scored;

        private static int _overkillDamped;
        private static float _overkillSum;

        private static int _frontBoosted;
        private static int _frontDamped;

        private static int _coordDiverted;
        private static int _coordEncouraged;

        private static int _focusPreferred;
        private static int _focusDamped;

        private static int _salientPenalised;
        private static int _consolidationRewarded;

        private static int _floorHit;
        private static int _hysteresisHeld;
        private static int _gatewayDefence;
        private static int _banditHunts;

        private static int _rejected;
        private static int _rejectedWhilePursuing;
        private static int _rejectedWithMemory;
        private static int _rejectedMemoryStale;
        private static int _rejectedOddsTooBad;
        private static int _pursuitHeld;
        private static int _defenceCorrected;
        private static int _activeSightings;
        private static int _settlementsWarned;
        private static int _exposureExploited;
        private static float _exposureSum;
        private static int _knowledgeJudged;
        private static int _knowledgeDamped;
        private static float _knowledgeSum;

        /// <summary>
        /// The field a write actually drives. Posture writes the party's objective - since
        /// game v1.5.7 removed <c>PartyObjective</c>, the mod's own posture registry
        /// (<c>WarPostureBehavior.GetPosture</c>) - while Command/BanditHunt drive movement
        /// (<c>SetPartyAiAction.GetActionForPatrollingAroundSettlement</c> /
        /// <c>SetMoveEngageParty</c>) - two different fields by design (SPEC SS5.2: posture
        /// is the single writer of the objective). The contention counter below
        /// only flags two subsystems holding the *same* channel at once, not merely the same party.
        /// </summary>
        public enum WriteChannel
        {
            Objective,
            Movement
        }

        /// <summary>
        /// Which subsystems hold each party's channel - the contention counter
        /// (AC13 / SPEC SS11.4). Two coordinators holding the same channel of the same
        /// party at the same time is the failure mode chain of command exists to remove;
        /// this is designed-in detection rather than hoping nobody notices lords twitching.
        /// A subsystem that releases its hold (order dropped or expired) before another
        /// takes the party is a sequential handoff, not contention. Releasing subsystems:
        /// Command (order dropped, expired, cleared or reset; released on the exact party it
        /// wrote) and BanditHunt (hunt ended, quarry lost, or yielding to a Command directive).
        /// Posture writes a different channel and never releases.
        /// </summary>
        private static readonly WriteContentionLedger<MobileParty, WriteChannel> _partyWrites
            = new WriteContentionLedger<MobileParty, WriteChannel>();

        private const int MaxContentionNamed = 5;

        /// <summary>
        /// Records that <paramref name="subsystem"/> drives this party's <paramref name="channel"/>
        /// and holds it until <see cref="ReleasePartyWrite"/>. Contention is another subsystem
        /// writing while it is still held.
        /// </summary>
        public static void RecordPartyWrite(MobileParty party, string subsystem, WriteChannel channel)
        {
            _partyWrites.Write(party, channel, subsystem);
        }

        /// <summary>
        /// Records that <paramref name="subsystem"/> stopped driving this party's
        /// <paramref name="channel"/> (its order ended), so a later writer is a handoff and
        /// not contention. No-op unless it currently holds the channel.
        /// </summary>
        public static void ReleasePartyWrite(MobileParty party, string subsystem, WriteChannel channel)
        {
            _partyWrites.Release(party, channel, subsystem);
        }

        /// <summary>
        /// Drops today's pending per-party write records without logging them - for a
        /// fresh campaign session, where statics that survived a previous campaign in the
        /// same process must not leak into today's diagnostics.
        /// </summary>
        public static void ResetContention()
        {
            _partyWrites.Clear();
        }

        /// <summary>
        /// Logs and clears today's contention, independent of whether any offensive scoring
        /// happened. Always writes one line - also when the count is zero - because an absent
        /// line would be indistinguishable from a counter that never ran, and the in-game
        /// acceptance criteria (Slice 1 AC13, Slice 2a AC23) need a checkable "0".
        /// </summary>
        private static void FlushContention()
        {
            int trackedParties = _partyWrites.TrackedPartyCount;
            List<WriteContention<MobileParty, WriteChannel>> clashes = _partyWrites.Contentions();
            int contentions = clashes.Count;
            List<string> named = new List<string>();
            foreach (WriteContention<MobileParty, WriteChannel> clash in clashes)
            {
                if (named.Count >= MaxContentionNamed)
                {
                    break;
                }
                string who = clash.Party.LeaderHero != null ? clash.Party.LeaderHero.Name.ToString() : clash.Party.Name.ToString();
                named.Add(string.Format("{0} ({1}, {2})", who, string.Join("+", new List<string>(clash.Writers).ToArray()), clash.Channel));
            }
            _partyWrites.Clear();

            if (contentions > 0)
            {
                WarAiLog.WriteEvent("Contention", string.Format(
                    "{0} part{1} written by more than one subsystem today: {2}",
                    contentions, contentions == 1 ? "y" : "ies", string.Join(", ", named.ToArray())));
            }
            else
            {
                // The checks of the detailed log need the explicit zero; the compact log
                // only reports contention when there is some.
                WarAiLog.WriteDetail("Contention", string.Format(
                    "0 parties written by more than one subsystem today (tracked {0} part{1})",
                    trackedParties, trackedParties == 1 ? "y" : "ies"));
            }
        }

        /// <summary>Records one offensive target evaluation and what each weight did to it.</summary>
        public static void RecordScore(float overkill, float front, float coord, float strategy, bool floored)
        {
            _scored++;

            if (overkill < 0.999f)
            {
                _overkillDamped++;
                _overkillSum += overkill;
            }

            if (front > 1.001f)
            {
                _frontBoosted++;
            }
            else if (front < 0.999f)
            {
                _frontDamped++;
            }

            if (coord < 0.999f)
            {
                _coordDiverted++;
            }
            else if (coord > 1.001f)
            {
                _coordEncouraged++;
            }

            if (strategy > 1.001f)
            {
                _focusPreferred++;
            }
            else if (strategy < 0.999f)
            {
                _focusDamped++;
            }

            if (floored)
            {
                _floorHit++;
            }
        }

        /// <summary>Records what the holdability judgement said about a conquest.</summary>
        public static void RecordHoldability(float bias)
        {
            if (bias < 0.999f)
            {
                _salientPenalised++;
            }
            else if (bias > 1.001f)
            {
                _consolidationRewarded++;
            }
        }

        public static void RecordHysteresisHold()
        {
            _hysteresisHeld++;
        }

        /// <summary>
        /// Traces why the hysteresis does or does not fire. It reported zero holds
        /// across two full playtests, and guessing at the cause has already failed
        /// once - these count each step of the path so the break is visible.
        /// </summary>
        public static void RecordRejectedTarget(bool wasPursuing, bool hadMemory, bool memoryStale, bool oddsTooBad)
        {
            _rejected++;
            if (wasPursuing)
            {
                _rejectedWhilePursuing++;
            }
            if (hadMemory)
            {
                _rejectedWithMemory++;
            }
            if (memoryStale)
            {
                _rejectedMemoryStale++;
            }
            if (oddsTooBad)
            {
                _rejectedOddsTooBad++;
            }
        }

        public static void RecordGatewayDefence()
        {
            _gatewayDefence++;
        }

        /// <summary>
        /// Typical attacker-to-defender ratio seen lately, used to keep "overwhelming"
        /// meaning the same thing as a campaign ages. Field armies outgrow garrisons
        /// over decades, so a fixed threshold slowly turns into a constant.
        /// </summary>
        private const float DefaultTypicalRatio = 1.5f;

        /// <summary>
        /// Learned per realm, not globally. A dominant kingdom whose fights are
        /// routinely lopsided would otherwise drag the threshold up for a small
        /// faction that never enjoys those odds, so the weak realm would stop
        /// damping attacks it should still be cautious about - and the reverse for
        /// a struggling one. Every other piece of this mod reasons per realm; this
        /// was the exception.
        /// </summary>
        private static readonly Dictionary<IFaction, RatioAccumulator> Ratios
            = new Dictionary<IFaction, RatioAccumulator>();

        private class RatioAccumulator
        {
            public float Typical = DefaultTypicalRatio;
            public float Sum;
            public int Count;
        }

        /// <summary>Typical odds this realm has been seeing lately.</summary>
        public static float TypicalRatioFor(IFaction faction)
        {
            if (faction == null)
            {
                return DefaultTypicalRatio;
            }
            return Ratios.TryGetValue(faction, out RatioAccumulator acc) ? acc.Typical : DefaultTypicalRatio;
        }

        /// <summary>
        /// Forgets what was learned from a previous campaign. The ratio feeds the
        /// overkill threshold on the scoring path, so carrying one campaign's power
        /// curve into another would change AI behaviour for reasons that have
        /// nothing to do with the game being played.
        /// </summary>
        public static void ResetForNewCampaign()
        {
            Ratios.Clear();
        }

        /// <summary>Feeds one observation into that realm's running average.</summary>
        public static void ObserveStrengthRatio(IFaction faction, float ourStrength, float defenderStrength)
        {
            if (faction == null || ourStrength <= 0f || defenderStrength <= 0f)
            {
                return;
            }

            if (!Ratios.TryGetValue(faction, out RatioAccumulator acc))
            {
                acc = new RatioAccumulator();
                Ratios[faction] = acc;
            }

            acc.Sum += ourStrength / defenderStrength;
            acc.Count++;
        }

        public static void RecordDefenceCorrection()
        {
            _defenceCorrected++;
        }

        public static void RecordPursuitHeld()
        {
            _pursuitHeld++;
        }

        /// <summary>Records that a target looked better because its owner was busy elsewhere.</summary>
        public static void RecordExposure(float exposure)
        {
            if (exposure > 1.001f)
            {
                _exposureExploited++;
                _exposureSum += exposure;
            }
        }

        /// <summary>
        /// Records how confidently a target could be judged. Counted separately from
        /// how many were damped: if nearly every target is fully known, the weight is
        /// doing nothing and the sighting radius is the thing to look at, not this.
        /// </summary>
        public static void RecordKnowledge(float knowledge)
        {
            _knowledgeJudged++;
            _knowledgeSum += knowledge;

            if (knowledge < 0.999f)
            {
                _knowledgeDamped++;
            }
        }

        public static void RecordSightings(int active, int settlementsWarned)
        {
            _activeSightings = active;
            _settlementsWarned = settlementsWarned;
        }

        public static void RecordBanditHunts(int count)
        {
            _banditHunts += count;
        }

        /// <summary>Writes the day's tally and starts a fresh one.</summary>
        public static void FlushDaily()
        {
            // Independent of offensive scoring below: contention can happen on a day
            // with zero attacks (e.g. an all-defensive realm), so it is not gated by
            // the same "nothing to report" early return.
            FlushContention();

            if (!WarAiLog.Enabled)
            {
                Reset();
                return;
            }

            if (_scored == 0)
            {
                Reset();
                return;
            }

            if (!WarAiLog.Diagnostics)
            {
                // The compact log keeps the day's tally for the weekly summary; the
                // counters are reset below in either mode.
                WarAiLog.Digest.AddEffectDay(_scored, _floorHit, _overkillDamped, _knowledgeDamped,
                    _pursuitHeld, _hysteresisHeld, _defenceCorrected);
                Reset();
                return;
            }

            WarAiLog.Section(WarAiLog.GameDate() + " - what the weights did");
            WarAiLog.Write("Effect", string.Format("{0} offensive targets scored", _scored));

            float averageOverkill = _overkillDamped > 0 ? _overkillSum / _overkillDamped : 1f;
            WarAiLog.Write("Effect", string.Format(
                "overkill damping: {0} targets ({1:P0} of them), average factor {2:F2}",
                _overkillDamped, Share(_overkillDamped), averageOverkill));

            WarAiLog.Write("Effect", string.Format(
                "front coherence: {0} on our front, {1} away from it", _frontBoosted, _frontDamped));

            WarAiLog.Write("Effect", string.Format(
                "coordination: {0} lords steered off crowded targets, {1} nudged to neglected ones",
                _coordDiverted, _coordEncouraged));

            WarAiLog.Write("Effect", string.Format(
                "war focus: {0} preferred (priority war), {1} damped (other fronts)",
                _focusPreferred, _focusDamped));

            WarAiLog.Write("Effect", string.Format(
                "border shape: {0} salients discouraged, {1} consolidating conquests favoured",
                _salientPenalised, _consolidationRewarded));

            WarAiLog.Write("Effect", string.Format(
                "score floor reached {0} times ({1:P0}) - high values mean the weights are damping too hard",
                _floorHit, Share(_floorHit)));

            WarAiLog.Write("Effect", string.Format(
                "pursuit kept its target: {0} ({1:P0}); commitments rescued outright: {2}; gateway posting: {3}",
                _pursuitHeld, Share(_pursuitHeld), _hysteresisHeld, _gatewayDefence));

            WarAiLog.Write("Effect", string.Format(
                "idle defenders sent after bandits: {0}", _banditHunts));

            WarAiLog.Write("Effect", string.Format(
                "sighting reports on file (one per observer, force and hour seen): {0}, settlements that have had word: {1}",
                _activeSightings, _settlementsWarned));

            WarAiLog.Write("Effect", string.Format(
                "defenders vanilla overlooked (nearby relief, player at full weight): {0} targets ({1:P0})",
                _defenceCorrected, Share(_defenceCorrected)));

            WarAiLog.Write("Effect", string.Format(
                "targets made more tempting by a distracted owner: {0} ({1:P0}), averaging x{2:F2}",
                _exposureExploited, Share(_exposureExploited), Average(_exposureSum, _exposureExploited)));

            // Both numbers matter: all-damped means the realm is blind and every
            // attack is being discouraged equally, which is no discrimination at all.
            WarAiLog.Write("Effect", string.Format(
                "targets judged on what was known: {0}, of which {1} were less than certain ({2:P0}); average confidence x{3:F2}",
                _knowledgeJudged, _knowledgeDamped,
                _knowledgeJudged > 0 ? (float)_knowledgeDamped / _knowledgeJudged : 0f,
                Average(_knowledgeSum, _knowledgeJudged)));

            // Per realm, since a dominant kingdom and a struggling one see quite
            // different odds and each should judge overkill by its own experience.
            foreach (KeyValuePair<IFaction, RatioAccumulator> pair in Ratios)
            {
                if (pair.Key != null && pair.Value.Typical > DefaultTypicalRatio * 1.1f)
                {
                    WarAiLog.Write("Effect", string.Format(
                        "  {0} typically fights at {1:F2}:1, so overkill is measured from there",
                        pair.Key.Name, pair.Value.Typical));
                }
            }

            // Where the hysteresis path breaks: each number is a stage, so the drop
            // between two of them is the answer.
            WarAiLog.Write("Effect", string.Format(
                "targets vanilla rejected: {0} ({1} of them by a lord already pursuing it); "
                + "of those, {2} had a remembered rating, {3} were too stale, {4} had odds too poor",
                _rejected, _rejectedWhilePursuing, _rejectedWithMemory, _rejectedMemoryStale, _rejectedOddsTooBad));

            Reset();
        }

        private static float Share(int count)
        {
            return _scored > 0 ? (float)count / _scored : 0f;
        }

        /// <summary>Mean weight over the cases it applied to; 1 (neutral) when there were none.</summary>
        private static float Average(float sum, int count)
        {
            return count > 0 ? sum / count : 1f;
        }

        private static void Reset()
        {
            _scored = 0;
            _overkillDamped = 0;
            _overkillSum = 0f;
            _frontBoosted = 0;
            _frontDamped = 0;
            _coordDiverted = 0;
            _coordEncouraged = 0;
            _focusPreferred = 0;
            _focusDamped = 0;
            _salientPenalised = 0;
            _consolidationRewarded = 0;
            _floorHit = 0;
            _hysteresisHeld = 0;
            _gatewayDefence = 0;
            _banditHunts = 0;
            _rejected = 0;
            _rejectedWhilePursuing = 0;
            _rejectedWithMemory = 0;
            _rejectedMemoryStale = 0;
            _rejectedOddsTooBad = 0;
            _pursuitHeld = 0;
            _defenceCorrected = 0;
            _exposureExploited = 0;
            _exposureSum = 0f;
            _knowledgeJudged = 0;
            _knowledgeDamped = 0;
            _knowledgeSum = 0f;

            // Carry each realm's observed odds forward as its new baseline, so the
            // threshold tracks the campaign rather than resetting each day.
            foreach (KeyValuePair<IFaction, RatioAccumulator> pair in Ratios)
            {
                RatioAccumulator acc = pair.Value;
                if (acc.Count <= 0)
                {
                    continue;
                }

                float observed = acc.Sum / acc.Count;
                // Smooth it: one unusual day should nudge the baseline, not redefine it.
                acc.Typical = acc.Typical * 0.8f + observed * 0.2f;
                acc.Sum = 0f;
                acc.Count = 0;
            }
        }
    }
}
