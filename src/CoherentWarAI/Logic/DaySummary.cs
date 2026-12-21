using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace CoherentWarAI.Logic
{
    /// <summary>One counter a feature line reports, with the words it is reported in.</summary>
    public sealed class DayResult
    {
        public DayResult(string counter, string label)
        {
            Counter = counter;
            Label = label;
        }

        public string Counter { get; }
        public string Label { get; }
    }

    /// <summary>
    /// One feature's line in the daily summary of the detailed log: how many decisions it
    /// took, how many of them were new or changed, and its most telling results.
    /// </summary>
    public sealed class DayFeature
    {
        public DayFeature(string key, string label, string enabledBy, bool changedKnown, params DayResult[] results)
        {
            Key = key;
            Label = label;
            EnabledBy = enabledBy;
            ChangedKnown = changedKnown;
            Results = results;
        }

        /// <summary>The name counters and <see cref="DecisionTracker"/> tallies are filed under.</summary>
        public string Key { get; }

        public string Label { get; }

        /// <summary>Name of the boolean setting that switches the feature on; null when it cannot be switched off.</summary>
        public string EnabledBy { get; }

        /// <summary>
        /// False when the feature's decisions are only counted, never logged one by one (target
        /// scoring runs hundreds of times an hour), so "new or changed" has no meaning for it.
        /// </summary>
        public bool ChangedKnown { get; }

        public DayResult[] Results { get; }
    }

    /// <summary>
    /// The day's counters for the daily summary block of the detailed log. A feature that did
    /// nothing still gets its line ("0 today"), because an absent line could not be told
    /// from a counter that never ran. Engine-free so it is unit-tested.
    /// </summary>
    public sealed class DaySummary
    {
        /// <summary>Counter name for the number of decisions a feature took.</summary>
        public const string Decisions = "decisions";

        /// <summary>Counter name for the number of those that were new or changed.</summary>
        public const string Changed = "changed";

        private readonly Dictionary<string, Dictionary<string, long>> _counts
            = new Dictionary<string, Dictionary<string, long>>(StringComparer.Ordinal);

        /// <summary>Adds to a counter.</summary>
        public void Add(string feature, string counter, long amount = 1)
        {
            Dictionary<string, long> counters = CountersOf(feature);
            counters.TryGetValue(counter, out long current);
            counters[counter] = current + amount;
        }

        /// <summary>Sets a counter that is a level rather than a tally (reports on file, for example).</summary>
        public void Set(string feature, string counter, long value)
        {
            CountersOf(feature)[counter] = value;
        }

        /// <summary>Counts one decision of a feature, and whether it was new or changed.</summary>
        public void Decided(string feature, bool changed)
        {
            Add(feature, Decisions);
            if (changed)
            {
                Add(feature, Changed);
            }
        }

        public long Get(string feature, string counter)
        {
            return _counts.TryGetValue(feature, out Dictionary<string, long> counters)
                && counters.TryGetValue(counter, out long value) ? value : 0;
        }

        /// <summary>Forgets every counter; the next day starts at zero.</summary>
        public void Clear()
        {
            _counts.Clear();
        }

        /// <summary>
        /// One text line per feature that <paramref name="isOn"/> accepts, in the order of
        /// <paramref name="features"/>. <paramref name="tallies"/> (from
        /// <see cref="DecisionTracker.TakeDayTally"/>) add to the counters under the same key.
        /// </summary>
        public List<string> Lines(IEnumerable<DayFeature> features, Func<DayFeature, bool> isOn, IList<DecisionTally> tallies)
        {
            Dictionary<string, DecisionTally> tallyByFeature = new Dictionary<string, DecisionTally>(StringComparer.Ordinal);
            if (tallies != null)
            {
                foreach (DecisionTally tally in tallies)
                {
                    tallyByFeature[tally.Feature] = tally;
                }
            }

            List<string> lines = new List<string>();
            foreach (DayFeature feature in features)
            {
                if (isOn != null && !isOn(feature))
                {
                    continue;
                }

                long decisions = Get(feature.Key, Decisions);
                long changed = Get(feature.Key, Changed);
                if (tallyByFeature.TryGetValue(feature.Key, out DecisionTally own))
                {
                    decisions += own.Decisions;
                    changed += own.Changed;
                }

                bool any = decisions != 0 || changed != 0;
                List<string> results = new List<string>(feature.Results.Length);
                foreach (DayResult result in feature.Results)
                {
                    long value = Get(feature.Key, result.Counter);
                    any |= value != 0;
                    results.Add(result.Label + " " + value.ToString(CultureInfo.InvariantCulture));
                }

                if (!any)
                {
                    lines.Add(feature.Label + ": 0 today");
                    continue;
                }

                string head = feature.ChangedKnown
                    ? string.Format(CultureInfo.InvariantCulture, "{0}: {1} decisions, {2} new or changed", feature.Label, decisions, changed)
                    : string.Format(CultureInfo.InvariantCulture, "{0}: {1} decisions", feature.Label, decisions);
                lines.Add(results.Count == 0 ? head : head + "; " + string.Join(", ", results.ToArray()));
            }
            return lines;
        }

        private Dictionary<string, long> CountersOf(string feature)
        {
            if (!_counts.TryGetValue(feature, out Dictionary<string, long> counters))
            {
                counters = new Dictionary<string, long>(StringComparer.Ordinal);
                _counts[feature] = counters;
            }
            return counters;
        }
    }

    /// <summary>
    /// The features the daily summary reports, with the names of their counters. The engine
    /// layer files its counts under these names, so a typo cannot silently drop a count.
    /// </summary>
    public static class DayFeatures
    {
        public const string Degreed = "degreed";
        public const string Coordination = "coordination";
        public const string Holdability = "holdability";
        public const string Hysteresis = "hysteresis";
        public const string Knowledge = "knowledge";
        public const string Distraction = "distraction";
        public const string Nearby = "nearby";
        public const string Sighting = "sighting";
        public const string Focus = "focus";
        public const string Posture = "posture";
        public const string Marshal = "marshal";
        public const string Chain = "chain";
        public const string Naval = "naval";
        public const string CrashGuard = "crashguard";
        public const string Gateways = "gateways";
        public const string GatewayDefence = "gatewaydefence";
        public const string Drill = "drill";
        public const string Patrol = "patrol";
        public const string Bandits = "bandits";
        public const string DefensePanel = "defensepanel";
        public const string WarSituation = "warsituation";
        public const string Garrisons = "garrisons";
        public const string ScoutSkill = "scoutskill";
        public const string WarMessages = "warmessages";
        public const string Encounters = "encounters";

        // Counter names; one namespace per summary, so shared names are fine.
        public const string Overkill = "overkill";
        public const string Passed = "passed";
        public const string Fought = "fought";
        public const string Floor = "floor";
        public const string FrontOn = "frontOn";
        public const string FrontOff = "frontOff";
        public const string Steered = "steered";
        public const string Nudged = "nudged";
        public const string Salients = "salients";
        public const string Consolidations = "consolidations";
        public const string PursuitHeld = "pursuitHeld";
        public const string Rescued = "rescued";
        public const string RejectedPursuing = "rejectedPursuing";
        public const string RejectedRemembered = "rejectedRemembered";
        public const string RejectedStale = "rejectedStale";
        public const string RejectedOdds = "rejectedOdds";
        public const string LessCertain = "lessCertain";
        public const string Exploited = "exploited";
        public const string Overlooked = "overlooked";
        public const string Reports = "reports";
        public const string Warned = "warned";
        public const string Preferred = "preferred";
        public const string Damped = "damped";
        public const string Realms = "realms";
        public const string MayAttack = "mayAttack";
        public const string Defend = "defend";
        public const string Marshals = "marshals";
        public const string Holders = "holders";
        public const string Issued = "issued";
        public const string Expired = "expired";
        public const string Dropped = "dropped";
        public const string Prevented = "prevented";
        public const string Posted = "posted";
        public const string Fiefs = "fiefs";
        public const string Xp = "xp";
        public const string Gold = "gold";
        public const string Out = "out";
        public const string Engagements = "engagements";
        public const string Merged = "merged";
        public const string MenBack = "menBack";
        public const string Ended = "ended";
        public const string Hunts = "hunts";
        public const string Opened = "opened";
        public const string Closed = "closed";
        public const string Clicks = "clicks";
        public const string Ranked = "ranked";
        public const string Raised = "raised";
        public const string Lowered = "lowered";
        public const string BelowPar = "belowPar";
        public const string SightingsShown = "sightingsShown";
        public const string SiegesShown = "siegesShown";
        public const string HeldBack = "heldBack";

        public static readonly DayFeature[] All =
        {
            new DayFeature(Degreed, "target de-greed", "EnableTargetDeGreed", false,
                new DayResult(Overkill, "overkill damped"), new DayResult(Floor, "at score floor"),
                new DayResult(FrontOn, "on our front"), new DayResult(FrontOff, "away from it")),
            new DayFeature(Coordination, "coordination", "EnableCoordination", false,
                new DayResult(Steered, "steered off crowded targets"), new DayResult(Nudged, "nudged to neglected ones")),
            new DayFeature(Holdability, "holdability", "EnableHoldability", false,
                new DayResult(Salients, "salients discouraged"), new DayResult(Consolidations, "consolidating conquests favoured")),
            new DayFeature(Hysteresis, "commitment hysteresis", "EnableCommitmentHysteresis", false,
                new DayResult(PursuitHeld, "pursuit kept its target"), new DayResult(Rescued, "commitments rescued"),
                new DayResult(RejectedPursuing, "of the rejected: by a pursuing lord"), new DayResult(RejectedRemembered, "with a remembered rating"),
                new DayResult(RejectedStale, "too stale"), new DayResult(RejectedOdds, "odds too poor")),
            new DayFeature(Knowledge, "attack only what is known", "EnableKnowledgeWeight", false,
                new DayResult(LessCertain, "less than certain")),
            new DayFeature(Distraction, "distracted owners", "EnableDistractionExploit", false,
                new DayResult(Exploited, "targets made more tempting")),
            new DayFeature(Nearby, "nearby defenders", "CountNearbyDefenders", false,
                new DayResult(Overlooked, "defenders vanilla overlooked")),
            new DayFeature(Sighting, "sighting network", "EnableSightingNetwork", false,
                new DayResult(Reports, "reports on file"), new DayResult(Warned, "settlements that had word")),
            new DayFeature(Focus, "enemy focus", "EnableEnemyFocus", true,
                new DayResult(Preferred, "targets preferred (priority war)"), new DayResult(Damped, "damped (other fronts)")),
            new DayFeature(Posture, "defensive posture", "EnableFixedRoles", true,
                new DayResult(Realms, "realms"), new DayResult(MayAttack, "lords may attack"), new DayResult(Defend, "defend")),
            new DayFeature(Marshal, "marshal doctrine", "EnableMarshalDoctrine", true,
                new DayResult(Marshals, "marshals in post")),
            new DayFeature(Chain, "chain of command", "EnableChainOfCommand", true,
                new DayResult(Holders, "holders changed")),
            new DayFeature(Naval, "naval orders", "EnableNavalOrders", true,
                new DayResult(Issued, "orders issued"), new DayResult(Expired, "expired"), new DayResult(Dropped, "dropped")),
            new DayFeature(CrashGuard, "War Sails crash guard", "EnableNavalCrashGuard", false,
                new DayResult(Prevented, "crashes prevented")),
            new DayFeature(Gateways, "gateway analysis", "EnableChokepointAnalysis", true,
                new DayResult(Ranked, "gateways ranked")),
            new DayFeature(GatewayDefence, "gateway defence", "EnableGatewayDefense", false,
                new DayResult(Posted, "gateway postings")),
            new DayFeature(Drill, "border drill", "EnableBorderDrill", true,
                new DayResult(Fiefs, "fiefs drilled"), new DayResult(Xp, "XP per man in total"), new DayResult(Gold, "extra wage gold (estimate)")),
            new DayFeature(Patrol, "guard patrols", "EnableGuardPatrols", true,
                new DayResult(Out, "patrols out"), new DayResult(Engagements, "engagements"), new DayResult(Merged, "merged back"),
                new DayResult(MenBack, "men back"), new DayResult(Ended, "ended")),
            new DayFeature(Bandits, "bandit hunting", "EnableBanditHunting", false,
                new DayResult(Hunts, "hunts started")),
            new DayFeature(DefensePanel, "defense panel", "EnableDefensePanel", false,
                new DayResult(Opened, "opened"), new DayResult(Closed, "closed"), new DayResult(Clicks, "clicks")),
            new DayFeature(WarSituation, "war situation window", "EnableWarSituationWindow", false,
                new DayResult(Opened, "opened"), new DayResult(Closed, "closed"), new DayResult(Clicks, "clicks")),
            // "decisions" here counts calls of the garrison model, not distinct fiefs: it is asked
            // again for the same fief by recruitment, the guard patrols and the defense panel.
            new DayFeature(Garrisons, "garrison threat awareness (model calls, not distinct fiefs)", "EnableGarrisonThreatAwareness", false,
                new DayResult(Raised, "calls above vanilla"), new DayResult(Lowered, "calls below vanilla (quiet interior)")),
            // "decisions" here counts observer-hours, one per lord party and hourly sighting pass.
            new DayFeature(ScoutSkill, "scout skill (lord-hours rated)", "EnableScoutSkill", false,
                new DayResult(BelowPar, "scouted below accomplished (shorter reach, less certain reports)")),
            // "decisions" here counts announcements considered before the repeat/strength/grace check.
            new DayFeature(WarMessages, "war messages (announcements considered)", "EnableWarMessages", false,
                new DayResult(SightingsShown, "sightings shown"), new DayResult(SiegesShown, "sieges shown"),
                new DayResult(HeldBack, "held back (repeat, too weak or grace)")),
            // Log only, guarded by the log itself; "decisions" counts encounters of enemy armies that began (T-0632).
            new DayFeature(Encounters, "enemy armies within search radius (decisions = encounters begun)", "EnableLogging", false,
                new DayResult(Passed, "passed without battle"), new DayResult(Fought, "fought"))
        };

        /// <summary>
        /// Whether the setting that switches <paramref name="feature"/> on is on in
        /// <paramref name="settings"/>. A feature without a switch, or a settings object that
        /// lacks the member, counts as on, so a rename cannot hide a feature.
        /// </summary>
        public static bool IsOn(object settings, DayFeature feature)
        {
            if (settings == null || feature.EnabledBy == null)
            {
                return true;
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            Type type = settings.GetType();
            object value = null;
            FieldInfo field = type.GetField(feature.EnabledBy, flags);
            if (field != null)
            {
                value = field.GetValue(settings);
            }
            else
            {
                PropertyInfo property = type.GetProperty(feature.EnabledBy, flags);
                if (property != null && property.CanRead)
                {
                    value = property.GetValue(settings, null);
                }
            }
            return !(value is bool) || (bool)value;
        }
    }
}
