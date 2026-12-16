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
    ///
    /// Thread safety: the scoring path calls the Record*/Observe* methods from the campaign AI's
    /// background thread while the daily flush runs on the main thread, so every counter and the
    /// per-realm ratios are touched under <see cref="WarAiLog.Gate"/> (in-memory work only).
    /// </summary>
    public static class WarAiStats
    {
        private static int _scored;

        private static int _overkillDamped;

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
        private static int _knowledgeJudged;
        private static int _knowledgeDamped;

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
        /// acceptance criteria (Slice 1 AC13, Slice 2a AC23) need a checkable "0". The one
        /// exception is the <paramref name="partial"/> block of a game that ends mid-day: its
        /// zero says nothing, and the checks would read it as a day on which the counter was dead.
        /// </summary>
        private static void FlushContention(bool partial)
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
            else if (!partial)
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
            lock (WarAiLog.Gate)
            {
                RecordScoreLocked(overkill, front, coord, strategy, floored);
            }
        }

        private static void RecordScoreLocked(float overkill, float front, float coord, float strategy, bool floored)
        {
            _scored++;
            if (WarAiLog.Diagnostics)
            {
                // The day's means tell whether a weight did anything on the whole; the counters below only count the cases.
                WarAiLog.ObserveFactor("overkill", overkill);
                WarAiLog.ObserveFactor("front", front);
                WarAiLog.ObserveFactor("coordination", coord);
                WarAiLog.ObserveFactor("focus", strategy);
            }

            if (overkill < 0.999f)
            {
                _overkillDamped++;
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
            lock (WarAiLog.Gate)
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
        }

        public static void RecordHysteresisHold()
        {
            lock (WarAiLog.Gate)
            {
                _hysteresisHeld++;
            }
        }

        /// <summary>
        /// Traces why the hysteresis does or does not fire. It reported zero holds
        /// across two full playtests, and guessing at the cause has already failed
        /// once - these count each step of the path so the break is visible.
        /// </summary>
        public static void RecordRejectedTarget(bool wasPursuing, bool hadMemory, bool memoryStale, bool oddsTooBad)
        {
            lock (WarAiLog.Gate)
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
        }

        public static void RecordGatewayDefence()
        {
            lock (WarAiLog.Gate)
            {
                _gatewayDefence++;
            }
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
            lock (WarAiLog.Gate)
            {
                return Ratios.TryGetValue(faction, out RatioAccumulator acc) ? acc.Typical : DefaultTypicalRatio;
            }
        }

        /// <summary>
        /// Forgets what was learned from a previous campaign. The ratio feeds the
        /// overkill threshold on the scoring path, so carrying one campaign's power
        /// curve into another would change AI behaviour for reasons that have
        /// nothing to do with the game being played.
        /// </summary>
        public static void ResetForNewCampaign()
        {
            lock (WarAiLog.Gate)
            {
                Ratios.Clear();
            }
        }

        /// <summary>Feeds one observation into that realm's running average.</summary>
        public static void ObserveStrengthRatio(IFaction faction, float ourStrength, float defenderStrength)
        {
            if (faction == null || ourStrength <= 0f || defenderStrength <= 0f)
            {
                return;
            }

            lock (WarAiLog.Gate)
            {
                if (!Ratios.TryGetValue(faction, out RatioAccumulator acc))
                {
                    acc = new RatioAccumulator();
                    Ratios[faction] = acc;
                }

                acc.Sum += ourStrength / defenderStrength;
                acc.Count++;
            }
        }

        public static void RecordDefenceCorrection()
        {
            lock (WarAiLog.Gate)
            {
                _defenceCorrected++;
            }
        }

        public static void RecordPursuitHeld()
        {
            lock (WarAiLog.Gate)
            {
                _pursuitHeld++;
            }
        }

        /// <summary>Records that a target looked better because its owner was busy elsewhere.</summary>
        public static void RecordExposure(float exposure)
        {
            lock (WarAiLog.Gate)
            {
                if (WarAiLog.Diagnostics)
                {
                    WarAiLog.ObserveFactor("exposure", exposure);
                }
                if (exposure > 1.001f)
                {
                    _exposureExploited++;
                }
            }
        }

        /// <summary>
        /// Records how confidently a target could be judged. Counted separately from
        /// how many were damped: if nearly every target is fully known, the weight is
        /// doing nothing and the sighting radius is the thing to look at, not this.
        /// </summary>
        public static void RecordKnowledge(float knowledge)
        {
            lock (WarAiLog.Gate)
            {
                _knowledgeJudged++;
                if (WarAiLog.Diagnostics)
                {
                    WarAiLog.ObserveFactor("knowledge", knowledge);
                }

                if (knowledge < 0.999f)
                {
                    _knowledgeDamped++;
                }
            }
        }

        public static void RecordSightings(int active, int settlementsWarned)
        {
            lock (WarAiLog.Gate)
            {
                _activeSightings = active;
                _settlementsWarned = settlementsWarned;
            }
        }

        public static void RecordBanditHunts(int count)
        {
            lock (WarAiLog.Gate)
            {
                _banditHunts += count;
            }
        }

        /// <summary>
        /// Hands the day's tally on and starts a fresh one: the detailed log gets it as the
        /// feature lines of the daily summary (<see cref="WarAiLog.EndDaySummary"/> writes them,
        /// "0 today" included), the compact log keeps it for the weekly summary.
        /// </summary>
        public static void FlushDaily(bool partial = false)
        {
            // Independent of offensive scoring below: contention can happen on a day
            // with zero attacks (e.g. an all-defensive realm), so it is not gated by
            // the same "nothing to report" early return.
            FlushContention(partial);

            lock (WarAiLog.Gate)
            {
                if (!WarAiLog.Enabled)
                {
                    Reset();
                    return;
                }

                if (WarAiLog.Diagnostics)
                {
                    FeedDaySummary();
                    Reset();
                    return;
                }

                if (_scored == 0)
                {
                    Reset();
                    return;
                }

                // The compact log keeps the day's tally for the weekly summary; the
                // counters are reset below in either mode.
                WarAiLog.Digest.AddEffectDay(_scored, _floorHit, _overkillDamped, _knowledgeDamped,
                    _pursuitHeld, _hysteresisHeld, _defenceCorrected);
                Reset();
            }
        }

        /// <summary>
        /// Files the day's counters under the features of the daily summary. Read on the main
        /// thread at the day's end, under <see cref="WarAiLog.Gate"/>; the scoring path that fills
        /// them runs on the AI thread.
        /// </summary>
        private static void FeedDaySummary()
        {
            DaySummary day = WarAiLog.Day;

            // Each realm's baseline: the odds it typically fights at, which the overkill damping
            // measures "overwhelming" from. It moves slowly (see Reset), so it is written every day.
            foreach (KeyValuePair<IFaction, RatioAccumulator> pair in Ratios)
            {
                if (pair.Key != null)
                {
                    WarAiLog.NoteDay(LogFigures.Baseline(pair.Key.Name.ToString(), pair.Value.Typical));
                }
            }

            day.Add(DayFeatures.Degreed, DaySummary.Decisions, _scored);
            day.Add(DayFeatures.Degreed, DayFeatures.Overkill, _overkillDamped);
            day.Add(DayFeatures.Degreed, DayFeatures.Floor, _floorHit);
            day.Add(DayFeatures.Degreed, DayFeatures.FrontOn, _frontBoosted);
            day.Add(DayFeatures.Degreed, DayFeatures.FrontOff, _frontDamped);

            day.Add(DayFeatures.Coordination, DaySummary.Decisions, _scored);
            day.Add(DayFeatures.Coordination, DayFeatures.Steered, _coordDiverted);
            day.Add(DayFeatures.Coordination, DayFeatures.Nudged, _coordEncouraged);

            day.Add(DayFeatures.Holdability, DaySummary.Decisions, _scored);
            day.Add(DayFeatures.Holdability, DayFeatures.Salients, _salientPenalised);
            day.Add(DayFeatures.Holdability, DayFeatures.Consolidations, _consolidationRewarded);

            // Where the hysteresis path breaks: each number is a stage, so the drop between
            // two of them is the answer.
            day.Add(DayFeatures.Hysteresis, DaySummary.Decisions, _rejected);
            day.Add(DayFeatures.Hysteresis, DayFeatures.PursuitHeld, _pursuitHeld);
            day.Add(DayFeatures.Hysteresis, DayFeatures.Rescued, _hysteresisHeld);
            day.Add(DayFeatures.Hysteresis, DayFeatures.RejectedPursuing, _rejectedWhilePursuing);
            day.Add(DayFeatures.Hysteresis, DayFeatures.RejectedRemembered, _rejectedWithMemory);
            day.Add(DayFeatures.Hysteresis, DayFeatures.RejectedStale, _rejectedMemoryStale);
            day.Add(DayFeatures.Hysteresis, DayFeatures.RejectedOdds, _rejectedOddsTooBad);

            // Both numbers matter: all damped means the realm is blind and every attack is
            // discouraged equally, which is no discrimination at all.
            day.Add(DayFeatures.Knowledge, DaySummary.Decisions, _knowledgeJudged);
            day.Add(DayFeatures.Knowledge, DayFeatures.LessCertain, _knowledgeDamped);

            day.Add(DayFeatures.Distraction, DaySummary.Decisions, _scored);
            day.Add(DayFeatures.Distraction, DayFeatures.Exploited, _exposureExploited);

            day.Add(DayFeatures.Nearby, DaySummary.Decisions, _scored);
            day.Add(DayFeatures.Nearby, DayFeatures.Overlooked, _defenceCorrected);

            day.Set(DayFeatures.Sighting, DayFeatures.Reports, _activeSightings);
            day.Set(DayFeatures.Sighting, DayFeatures.Warned, _settlementsWarned);

            day.Add(DayFeatures.Focus, DayFeatures.Preferred, _focusPreferred);
            day.Add(DayFeatures.Focus, DayFeatures.Damped, _focusDamped);

            day.Add(DayFeatures.GatewayDefence, DaySummary.Decisions, _gatewayDefence);
            day.Add(DayFeatures.GatewayDefence, DayFeatures.Posted, _gatewayDefence);

            day.Add(DayFeatures.Bandits, DaySummary.Decisions, _banditHunts);
            day.Add(DayFeatures.Bandits, DayFeatures.Hunts, _banditHunts);
        }

        private static void Reset()
        {
            _scored = 0;
            _overkillDamped = 0;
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
            _knowledgeJudged = 0;
            _knowledgeDamped = 0;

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
