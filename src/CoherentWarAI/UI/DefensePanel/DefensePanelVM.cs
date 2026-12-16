using System;
using System.Collections.Generic;
using CoherentWarAI.Behaviors;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CoherentWarAI.UI.DefensePanel
{
    /// <summary>One label / value row, optionally with a fill bar (0..1), and its hint.</summary>
    public sealed class DefenseRowVM : ViewModel
    {
        private string _label = string.Empty;
        private string _value = string.Empty;
        private float _fill;
        private HintViewModel _hint = new HintViewModel();

        [DataSourceProperty]
        public string Label
        {
            get { return _label; }
            set { SetField(ref _label, value, nameof(Label)); }
        }

        [DataSourceProperty]
        public string Value
        {
            get { return _value; }
            set { SetField(ref _value, value, nameof(Value)); }
        }

        [DataSourceProperty]
        public float Fill
        {
            get { return _fill; }
            set
            {
                if (Math.Abs(_fill - value) > 0.0001f)
                {
                    _fill = value;
                    OnPropertyChangedWithValue(value, nameof(Fill));
                }
            }
        }

        [DataSourceProperty]
        public HintViewModel Hint
        {
            get { return _hint; }
            set { SetField(ref _hint, value, nameof(Hint)); }
        }

    }

    /// <summary>One known enemy group: name, strength and distance, with the shared list hint.</summary>
    public sealed class DefenseEnemyVM : ViewModel
    {
        public DefenseEnemyVM(string name, string strength, string distance, HintViewModel hint)
        {
            Name = name;
            StrengthText = strength;
            DistanceText = distance;
            Hint = hint;
        }

        [DataSourceProperty]
        public string Name { get; }

        [DataSourceProperty]
        public string StrengthText { get; }

        [DataSourceProperty]
        public string DistanceText { get; }

        [DataSourceProperty]
        public HintViewModel Hint { get; }
    }

    /// <summary>
    /// Data source of the defense panel (slice G3). Built from a <see cref="DefensePanelSnapshot"/>
    /// through <see cref="DefensePanelPlanner"/>; every visible string is a localizable TextObject.
    /// </summary>
    public sealed class DefensePanelVM : ViewModel
    {
        /// <summary>Enemy rows shown; the rest collapses into one "and N more" line.</summary>
        public const int MaxEnemyRows = 4;

        private readonly Settlement _settlement;
        private readonly Action _close;
        private readonly MBBindingList<DefenseEnemyVM> _enemies = new MBBindingList<DefenseEnemyVM>();

        private string _title = string.Empty;
        private string _context = string.Empty;
        private string _reason = string.Empty;
        private string _wage = string.Empty;
        private bool _hasWage;
        private string _advice = string.Empty;
        private string _patrolStatus = string.Empty;
        private string _moreEnemies = string.Empty;
        private bool _hasMoreEnemies;
        private bool _hasEnemies;
        private bool _patrolEnabled;
        private bool _loading;

        public DefensePanelVM(Settlement settlement, DefensePanelSnapshot snapshot, Action close)
        {
            _settlement = settlement;
            _close = close;
            SectionThreat = T("{=CWAI_DefSecThreat}Threat");
            SectionGarrison = T("{=CWAI_DefSecGarrison}Garrison against enemy");
            SectionTarget = T("{=CWAI_DefSecTarget}Target size");
            SectionAdvice = T("{=CWAI_DefSecAdvice}Recommendation");
            SectionPatrol = T("{=CWAI_DefSecPatrol}Patrol");
            SectionDrill = T("{=CWAI_DefSecDrill}Drill");
            EnemiesHeader = T("{=CWAI_DefEnemiesHeader}Known enemy groups");
            NoEnemiesText = T("{=CWAI_DefNoEnemies}No enemy group is known near this fief.");
            CloseText = T("{=CWAI_DefClose}Close");
            CloseHint = new HintViewModel(new TextObject("{=CWAI_DefCloseHint}Close the window. Esc does the same."));
            PatrolLabel = T("{=CWAI_DefPatrolLabel}Send out a guard patrol");
            PatrolHint = new HintViewModel(new TextObject("{=CWAI_DefPatrolHint}On: the garrison may send a detachment to guard the surroundings. Off: it stays inside the walls. Applies to this fief only."));
            PatrolStatusHint = new HintViewModel(new TextObject("{=CWAI_DefPatrolStatusHint}Whether a guard detachment of this garrison is on the map right now."));
            EnemiesHint = new HintViewModel(new TextObject("{=CWAI_DefEnemiesHint}Reported by the sighting network of your realm. Strength is the estimate for the group, for an army leader the whole army. Distance is days of travel at the speed of an average lord's party."));
            ReasonHint = new HintViewModel(new TextObject("{=CWAI_DefReasonHint}How the target is made up: the vanilla ideal for this fief, times a factor that rises for border fiefs, gateways and threatened fiefs."));
            WageHint = new HintViewModel(new TextObject("{=CWAI_DefWageHint}The garrison wage limit set in the town screen. A limit below the target keeps the garrison below it."));
            AdviceHint = new HintViewModel(new TextObject("{=CWAI_DefAdviceHint}One piece of advice from the numbers above. Order: siege, wage limit, enemy at the gate, recruiting."));

            ThreatRow = new DefenseRowVM
            {
                Label = T("{=CWAI_DefThreatLabel}Threat level"),
                Hint = new HintViewModel(new TextObject("{=CWAI_DefThreatHint}Known hostile strength near the fief against garrison and militia. Watchful from 10 %, threatened from 50 %, severe from 100 %. A siege is always the highest level.")),
            };
            OwnRow = new DefenseRowVM
            {
                Label = T("{=CWAI_DefOwnLabel}Garrison and militia"),
                Hint = new HintViewModel(new TextObject("{=CWAI_DefOwnHint}Current strength of the garrison plus the town militia. The stronger side of the two bars fills its bar.")),
            };
            EnemyRow = new DefenseRowVM
            {
                Label = T("{=CWAI_DefEnemyLabel}Known enemies"),
                Hint = new HintViewModel(new TextObject("{=CWAI_DefEnemyHint}Sum of the strength of all enemy groups known near the fief. Unknown groups are not counted.")),
            };
            TargetRow = new DefenseRowVM
            {
                Label = T("{=CWAI_DefTargetLabel}Garrison / target"),
                Hint = new HintViewModel(new TextObject("{=CWAI_DefTargetHint}Actual garrison strength against the target size. The bar is full when the garrison has reached the target.")),
            };
            DrillRow = new DefenseRowVM
            {
                Label = T("{=CWAI_DefDrillLabel}Border drill"),
                Hint = new HintViewModel(new TextObject("{=CWAI_DefDrillHint}Daily experience each man of the garrison gains from the border drill, and the extra wage it costs per day.")),
            };

            ApplySnapshot(snapshot);
        }

        [DataSourceProperty] public string SectionThreat { get; }
        [DataSourceProperty] public string SectionGarrison { get; }
        [DataSourceProperty] public string SectionTarget { get; }
        [DataSourceProperty] public string SectionAdvice { get; }
        [DataSourceProperty] public string SectionPatrol { get; }
        [DataSourceProperty] public string SectionDrill { get; }
        [DataSourceProperty] public string EnemiesHeader { get; }
        [DataSourceProperty] public string NoEnemiesText { get; }
        [DataSourceProperty] public string CloseText { get; }
        [DataSourceProperty] public string PatrolLabel { get; }
        [DataSourceProperty] public HintViewModel CloseHint { get; }
        [DataSourceProperty] public HintViewModel PatrolHint { get; }
        [DataSourceProperty] public HintViewModel PatrolStatusHint { get; }
        [DataSourceProperty] public HintViewModel EnemiesHint { get; }
        [DataSourceProperty] public HintViewModel ReasonHint { get; }
        [DataSourceProperty] public HintViewModel WageHint { get; }
        [DataSourceProperty] public HintViewModel AdviceHint { get; }
        [DataSourceProperty] public DefenseRowVM ThreatRow { get; }
        [DataSourceProperty] public DefenseRowVM OwnRow { get; }
        [DataSourceProperty] public DefenseRowVM EnemyRow { get; }
        [DataSourceProperty] public DefenseRowVM TargetRow { get; }
        [DataSourceProperty] public DefenseRowVM DrillRow { get; }
        [DataSourceProperty] public MBBindingList<DefenseEnemyVM> Enemies => _enemies;

        [DataSourceProperty]
        public string Title
        {
            get { return _title; }
            private set { Set(ref _title, value, nameof(Title)); }
        }

        [DataSourceProperty]
        public string Context
        {
            get { return _context; }
            private set { Set(ref _context, value, nameof(Context)); }
        }

        [DataSourceProperty]
        public string ReasonText
        {
            get { return _reason; }
            private set { Set(ref _reason, value, nameof(ReasonText)); }
        }

        [DataSourceProperty]
        public string WageText
        {
            get { return _wage; }
            private set { Set(ref _wage, value, nameof(WageText)); }
        }

        [DataSourceProperty]
        public bool HasWage
        {
            get { return _hasWage; }
            private set
            {
                if (_hasWage != value)
                {
                    _hasWage = value;
                    OnPropertyChangedWithValue(value, nameof(HasWage));
                }
            }
        }

        [DataSourceProperty]
        public string AdviceText
        {
            get { return _advice; }
            private set { Set(ref _advice, value, nameof(AdviceText)); }
        }

        /// <summary>Patrol detachment status line (men out, hours out) from the snapshot.</summary>
        [DataSourceProperty]
        public string PatrolStatusText
        {
            get { return _patrolStatus; }
            private set { Set(ref _patrolStatus, value, nameof(PatrolStatusText)); }
        }

        [DataSourceProperty]
        public string MoreEnemiesText
        {
            get { return _moreEnemies; }
            private set { Set(ref _moreEnemies, value, nameof(MoreEnemiesText)); }
        }

        [DataSourceProperty]
        public bool HasMoreEnemies
        {
            get { return _hasMoreEnemies; }
            private set
            {
                if (_hasMoreEnemies != value)
                {
                    _hasMoreEnemies = value;
                    OnPropertyChangedWithValue(value, nameof(HasMoreEnemies));
                }
            }
        }

        [DataSourceProperty]
        public bool HasEnemies
        {
            get { return _hasEnemies; }
            private set
            {
                if (_hasEnemies != value)
                {
                    _hasEnemies = value;
                    OnPropertyChangedWithValue(value, nameof(HasEnemies));
                    OnPropertyChanged(nameof(HasNoEnemies));
                }
            }
        }

        [DataSourceProperty]
        public bool HasNoEnemies => !_hasEnemies;

        /// <summary>Two-way bound to the patrol toggle; a change is stored through the behavior at once.</summary>
        [DataSourceProperty]
        public bool PatrolEnabled
        {
            get { return _patrolEnabled; }
            set
            {
                if (_patrolEnabled == value)
                {
                    return;
                }
                _patrolEnabled = value;
                OnPropertyChangedWithValue(value, nameof(PatrolEnabled));
                if (!_loading)
                {
                    try
                    {
                        DefensePanelBehavior.SetPlayerPatrolEnabled(_settlement, value);
                        WarAiLog.Ui("defense panel", "patrol toggle at " + _settlement.Name + " switched " + (value ? "on" : "off"));
                        WarAiLog.Count(DayFeatures.DefensePanel, DayFeatures.Clicks);
                    }
                    catch (Exception exception)
                    {
                        WarAiLog.ErrorOnce("DefensePanel.SetPatrol", exception);
                    }
                }
            }
        }

        public void ExecuteClose()
        {
            _close?.Invoke();
        }

        /// <summary>Reads the engine state again and refills every text. Never throws.</summary>
        public void Refresh()
        {
            try
            {
                ApplySnapshot(DefensePanelSnapshotBuilder.Build(_settlement));
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DefensePanel.Refresh", exception);
            }
        }

        private void ApplySnapshot(DefensePanelSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }
            try
            {
                Apply(snapshot, DefensePanelPlanner.Plan(snapshot));
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DefensePanel.Apply", exception);
            }
        }

        private void Apply(DefensePanelSnapshot s, DefensePanelView v)
        {
            Title = new TextObject("{=CWAI_DefTitle}Defense of {FIEF}")
                .SetTextVariable("FIEF", _settlement.Name).ToString();
            TextObject level = LevelText(v.ThreatLevel);
            Context = new TextObject("{=CWAI_DefContext}{REALM} - threat: {LEVEL}")
                .SetTextVariable("REALM", _settlement.MapFaction?.Name ?? _settlement.Name)
                .SetTextVariable("LEVEL", level).ToString();

            ThreatRow.Value = new TextObject("{=CWAI_DefThreatValue}{LEVEL}, enemy at {PERCENT} % of the defence")
                .SetTextVariable("LEVEL", level)
                .SetTextVariable("PERCENT", (int)Math.Round(Math.Max(0f, DefensePanelPlanner.Finite(v.ThreatValue)) * 100f)).ToString();
            OwnRow.Value = Strength(v.OwnStrength);
            OwnRow.Fill = v.OwnBar;
            EnemyRow.Value = Strength(v.EnemyStrength);
            EnemyRow.Fill = v.EnemyBar;

            RefillEnemies(s);

            TargetRow.Value = new TextObject("{=CWAI_DefTargetValue}{ACTUAL} / {TARGET} strength")
                .SetTextVariable("ACTUAL", v.ActualStrength)
                .SetTextVariable("TARGET", v.TargetStrength).ToString();
            TargetRow.Fill = v.TargetFill;

            int ideal = (int)Math.Round(s.VanillaIdealStrength);
            float raise = s.TargetMultiplier - 1f;
            ReasonText = (raise >= 0.005f
                ? new TextObject("{=CWAI_DefReasonRaised}Vanilla ideal is {IDEAL} strength, raised by {PERCENT} % for border position, gateway role and threat.")
                    .SetTextVariable("PERCENT", (int)Math.Round(raise * 100f))
                : new TextObject("{=CWAI_DefReasonPlain}No extra target for border position, gateway role or threat. The vanilla ideal of {IDEAL} strength applies."))
                .SetTextVariable("IDEAL", ideal).ToString();

            HasWage = v.HasWageLimit;
            WageText = v.HasWageLimit
                ? new TextObject("{=CWAI_DefWageLimit}Wage limit {GOLD} gold/day pays for about {STRENGTH} strength.")
                    .SetTextVariable("GOLD", v.WageLimit)
                    .SetTextVariable("STRENGTH", v.WageLimitStrength).ToString()
                : string.Empty;

            AdviceText = AdviceTextObject(v.Recommendation).ToString();

            _loading = true;
            PatrolEnabled = v.PatrolEnabled;
            _loading = false;
            PatrolStatusText = (v.DetachmentOut
                ? new TextObject("{=CWAI_DefPatrolOut}Patrol out: {MEN} men, {HOURS} h")
                    .SetTextVariable("MEN", v.DetachmentMen)
                    .SetTextVariable("HOURS", v.DetachmentHours)
                : new TextObject("{=CWAI_DefPatrolNone}No detachment out")).ToString();

            DrillRow.Value = v.DrillXp > 0
                ? new TextObject("{=CWAI_DefDrillValue}+{XP} XP/day, {GOLD} gold/day (+{PERCENT} % wage)")
                    .SetTextVariable("XP", v.DrillXp)
                    .SetTextVariable("GOLD", v.DrillGoldPerDay)
                    .SetTextVariable("PERCENT", v.DrillWagePercent).ToString()
                : new TextObject("{=CWAI_DefDrillNone}No border drill").ToString();
        }

        private void RefillEnemies(DefensePanelSnapshot s)
        {
            _enemies.Clear();
            IReadOnlyList<KnownEnemyGroup> known = s.KnownEnemies ?? new KnownEnemyGroup[0];
            List<KnownEnemyGroup> sorted = new List<KnownEnemyGroup>(known);
            sorted.Sort((a, b) => b.Strength.CompareTo(a.Strength));
            float speed = Campaign.Current?.EstimatedAverageLordPartySpeed ?? 0f;
            for (int i = 0; i < sorted.Count && i < MaxEnemyRows; i++)
            {
                KnownEnemyGroup group = sorted[i];
                float days = DefensePanelPlanner.TravelDays(group.Distance, speed);
                _enemies.Add(new DefenseEnemyVM(
                    group.Name,
                    Strength(group.Strength),
                    new TextObject("{=CWAI_DefDistance}{DAYS} days away")
                        .SetTextVariable("DAYS", DefensePanelPlanner.Finite(days).ToString("0.0", System.Globalization.CultureInfo.CurrentUICulture)).ToString(),
                    EnemiesHint));
            }
            HasEnemies = sorted.Count > 0;
            int more = sorted.Count - MaxEnemyRows;
            HasMoreEnemies = more > 0;
            MoreEnemiesText = more > 0
                ? new TextObject("{=CWAI_DefMoreEnemies}and {COUNT} more groups").SetTextVariable("COUNT", more).ToString()
                : string.Empty;
        }

        private static string Strength(float value)
        {
            return new TextObject("{=CWAI_DefStrength}{STRENGTH} strength")
                .SetTextVariable("STRENGTH", (int)Math.Round(Math.Max(0f, DefensePanelPlanner.Finite(value)))).ToString();
        }

        private static TextObject LevelText(DefenseThreatLevel level)
        {
            switch (level)
            {
                case DefenseThreatLevel.Watchful: return new TextObject("{=CWAI_DefLevelWatchful}Watchful");
                case DefenseThreatLevel.Threatened: return new TextObject("{=CWAI_DefLevelThreatened}Threatened");
                case DefenseThreatLevel.Severe: return new TextObject("{=CWAI_DefLevelSevere}Severe");
                case DefenseThreatLevel.Besieged: return new TextObject("{=CWAI_DefLevelBesieged}Besieged");
                default: return new TextObject("{=CWAI_DefLevelCalm}Calm");
            }
        }

        // The recommendation switches at this share of the target (DefensePanelPlanner.Recommend).
        private static int RecruitPercent => (int)Math.Round(DefensePanelPlanner.RecruitBelowTargetShare * 100f);

        private static TextObject AdviceTextObject(DefenseRecommendation advice)
        {
            switch (advice)
            {
                case DefenseRecommendation.UnderSiege: return new TextObject("{=CWAI_DefAdviceSiege}Under siege: hold the walls and relieve the fief.");
                case DefenseRecommendation.RaiseWageLimit: return new TextObject("{=CWAI_DefAdviceWage}Raise the wage limit: it pays for less garrison than the target.");
                case DefenseRecommendation.HoldTroops: return new TextObject("{=CWAI_DefAdviceHold}Enemy at the gate: keep the garrison and any lords here.");
                case DefenseRecommendation.Recruit: return new TextObject("{=CWAI_DefAdviceRecruit}The garrison is below {PERCENT} % of its target: recruit more troops.")
                    .SetTextVariable("PERCENT", RecruitPercent);
                default: return new TextObject("{=CWAI_DefAdviceCalm}Calm and at least {PERCENT} % manned: troops may take the field.")
                    .SetTextVariable("PERCENT", RecruitPercent);
            }
        }

        private static string T(string text)
        {
            return new TextObject(text).ToString();
        }

        private void Set(ref string field, string value, string name)
        {
            if (field != value)
            {
                field = value;
                OnPropertyChangedWithValue(value, name);
            }
        }
    }
}
