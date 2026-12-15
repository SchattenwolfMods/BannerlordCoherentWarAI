using System;
using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.UI.DefensePanel;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CoherentWarAI.UI.WarSituation
{
    /// <summary>One list row: a name on the left, a detail in the middle, a figure on the right, one hint.</summary>
    public sealed class WarListRowVM : ViewModel
    {
        public WarListRowVM(string name, string detail, string figure, HintViewModel hint)
        {
            Name = name;
            Detail = detail;
            Figure = figure;
            Hint = hint;
        }

        [DataSourceProperty] public string Name { get; }
        [DataSourceProperty] public string Detail { get; }
        [DataSourceProperty] public string Figure { get; }
        [DataSourceProperty] public HintViewModel Hint { get; }
    }

    /// <summary>
    /// One section's list for the window: the rows, the "and N more" line and the explicit
    /// empty-state text shown when there are no rows.
    /// </summary>
    public sealed class WarListVM : ViewModel
    {
        private readonly MBBindingList<WarListRowVM> _rows = new MBBindingList<WarListRowVM>();
        private string _more = string.Empty;
        private bool _hasMore;
        private bool _hasRows;

        public WarListVM(string emptyText, HintViewModel hint)
        {
            EmptyText = emptyText;
            Hint = hint;
        }

        [DataSourceProperty] public string EmptyText { get; }
        [DataSourceProperty] public HintViewModel Hint { get; }
        [DataSourceProperty] public MBBindingList<WarListRowVM> Rows => _rows;

        [DataSourceProperty]
        public string MoreText
        {
            get { return _more; }
            private set { SetField(ref _more, value, nameof(MoreText)); }
        }

        [DataSourceProperty]
        public bool HasMore
        {
            get { return _hasMore; }
            private set
            {
                if (_hasMore != value)
                {
                    _hasMore = value;
                    OnPropertyChangedWithValue(value, nameof(HasMore));
                }
            }
        }

        [DataSourceProperty]
        public bool HasRows
        {
            get { return _hasRows; }
            private set
            {
                if (_hasRows != value)
                {
                    _hasRows = value;
                    OnPropertyChangedWithValue(value, nameof(HasRows));
                    OnPropertyChanged(nameof(HasNoRows));
                }
            }
        }

        [DataSourceProperty]
        public bool HasNoRows => !_hasRows;

        public void Fill(List<WarListRowVM> rows, int more, string moreText)
        {
            _rows.Clear();
            foreach (WarListRowVM row in rows)
            {
                _rows.Add(row);
            }
            HasRows = rows.Count > 0;
            HasMore = more > 0;
            MoreText = more > 0 ? moreText : string.Empty;
        }
    }

    /// <summary>
    /// Data source of the war situation window (slice 2). Built from a
    /// <see cref="WarSituationSnapshot"/> through <see cref="WarSituationPlanner"/>; every
    /// visible string is a localizable TextObject. Read-only: nothing here changes the game.
    /// </summary>
    public sealed class WarSituationVM : ViewModel
    {
        private readonly Action _close;
        private string _context = string.Empty;

        public WarSituationVM(WarSituationSnapshot snapshot, Action close)
        {
            _close = close;
            Title = T("{=CWAI_WsTitle}War situation");
            SectionPosture = T("{=CWAI_WsSecPosture}Stance");
            SectionMarshals = T("{=CWAI_WsSecMarshals}Marshals");
            SectionEnemy = T("{=CWAI_WsSecEnemy}Primary enemy");
            SectionFiefs = T("{=CWAI_WsSecFiefs}Threatened fiefs");
            SectionSightings = T("{=CWAI_WsSecSightings}Recent sightings");
            SectionPatrols = T("{=CWAI_WsSecPatrols}Naval patrols");
            CloseText = T("{=CWAI_WsClose}Close");
            CloseHint = new HintViewModel(new TextObject("{=CWAI_WsCloseHint}Close the window. Esc or the window key does the same."));

            ThreatRow = Row("{=CWAI_WsThreatLabel}Threatened area",
                "{=CWAI_WsThreatHint}Share of your realm's fortified area under threat: a siege or an enemy near the gate counts fully. The bar is full when the whole realm is threatened. A high share keeps most lords on the defensive.");
            AttackersRow = Row("{=CWAI_WsAttackersLabel}Lords who may attack",
                "{=CWAI_WsAttackersHint}Lords of your realm allowed to go on the offensive today, of all lords who take part in the war. The rest defend.");
            OffenseRow = Row("{=CWAI_WsOffenseLabel}Offense",
                "{=CWAI_WsOffenseHint}Marshals who lead the conquests of your realm.");
            DefenseRow = Row("{=CWAI_WsDefenseLabel}Defense",
                "{=CWAI_WsDefenseHint}The marshal who holds your own ground: stance, gateways and relief of fiefs.");
            NavalRow = Row("{=CWAI_WsNavalLabel}Naval",
                "{=CWAI_WsNavalHint}The admiral who runs the sea lanes and ports of your realm.");
            EnemyRow = Row("{=CWAI_WsEnemyLabel}Enemy to finish first",
                "{=CWAI_WsEnemyHint}The war your realm presses first: the front where your territory meets theirs the most.");

            Fiefs = new WarListVM(T("{=CWAI_WsNoFiefs}No fief of your realm is threatened."),
                new HintViewModel(new TextObject("{=CWAI_WsFiefsHint}Fiefs under siege come first, then those with an enemy before the gate, most threatened first. The figure is the threat against the fief's defence.")));
            Sightings = new WarListVM(T("{=CWAI_WsNoSightings}No enemy force is known to your realm."),
                new HintViewModel(new TextObject("{=CWAI_WsSightingsHint}Enemy forces your realm's lords have reported, newest first. Position and strength are as reported then, not live. Strength is the estimate for the force.")));
            Patrols = new WarListVM(T("{=CWAI_WsNoPatrols}No naval patrol is out."),
                new HintViewModel(new TextObject("{=CWAI_WsPatrolsHint}Naval patrols your admiral has ordered and that are still running, with the port they are anchored at.")));

            ApplySnapshot(snapshot);
        }

        [DataSourceProperty] public string Title { get; }
        [DataSourceProperty] public string SectionPosture { get; }
        [DataSourceProperty] public string SectionMarshals { get; }
        [DataSourceProperty] public string SectionEnemy { get; }
        [DataSourceProperty] public string SectionFiefs { get; }
        [DataSourceProperty] public string SectionSightings { get; }
        [DataSourceProperty] public string SectionPatrols { get; }
        [DataSourceProperty] public string CloseText { get; }
        [DataSourceProperty] public HintViewModel CloseHint { get; }
        [DataSourceProperty] public DefenseRowVM ThreatRow { get; }
        [DataSourceProperty] public DefenseRowVM AttackersRow { get; }
        [DataSourceProperty] public DefenseRowVM OffenseRow { get; }
        [DataSourceProperty] public DefenseRowVM DefenseRow { get; }
        [DataSourceProperty] public DefenseRowVM NavalRow { get; }
        [DataSourceProperty] public DefenseRowVM EnemyRow { get; }
        [DataSourceProperty] public WarListVM Fiefs { get; }
        [DataSourceProperty] public WarListVM Sightings { get; }
        [DataSourceProperty] public WarListVM Patrols { get; }

        [DataSourceProperty]
        public string Context
        {
            get { return _context; }
            private set { SetField(ref _context, value, nameof(Context)); }
        }

        public void ExecuteClose()
        {
            _close?.Invoke();
        }

        private void ApplySnapshot(WarSituationSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }
            try
            {
                Apply(snapshot, WarSituationPlanner.Plan(snapshot));
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("WarSituation.Apply", exception);
            }
        }

        private void Apply(WarSituationSnapshot s, WarSituationView v)
        {
            Context = new TextObject("{=CWAI_WsContext}{REALM} - what your realm knows")
                .SetTextVariable("REALM", s.RealmName).ToString();

            ThreatRow.Value = new TextObject("{=CWAI_WsThreatValue}{PERCENT} % of the area")
                .SetTextVariable("PERCENT", v.ThreatPercent).ToString();
            ThreatRow.Fill = v.ThreatPercent / 100f;
            AttackersRow.Value = new TextObject("{=CWAI_WsAttackersValue}{ALLOWED} of {TOTAL}")
                .SetTextVariable("ALLOWED", v.AttackersAllowed)
                .SetTextVariable("TOTAL", v.LordCount).ToString();

            OffenseRow.Value = Holders(v.Offense);
            DefenseRow.Value = Holders(v.Defense);
            NavalRow.Value = Holders(v.Naval);
            EnemyRow.Value = v.PrimaryEnemy ?? T("{=CWAI_WsNoEnemy}None chosen");

            Fiefs.Fill(FiefRows(v), v.MoreFiefs,
                new TextObject("{=CWAI_WsMoreFiefs}and {COUNT} more fiefs").SetTextVariable("COUNT", v.MoreFiefs).ToString());
            Sightings.Fill(SightingRows(v), v.MoreSightings,
                new TextObject("{=CWAI_WsMoreSightings}and {COUNT} more sightings").SetTextVariable("COUNT", v.MoreSightings).ToString());
            Patrols.Fill(PatrolRows(v), v.MorePatrols,
                new TextObject("{=CWAI_WsMorePatrols}and {COUNT} more patrols").SetTextVariable("COUNT", v.MorePatrols).ToString());
        }

        private List<WarListRowVM> FiefRows(WarSituationView v)
        {
            List<WarListRowVM> rows = new List<WarListRowVM>();
            foreach (FiefRow fief in v.Fiefs)
            {
                string reason = fief.Reason == FiefThreatReason.Siege
                    ? T("{=CWAI_WsReasonSiege}Under siege")
                    : T("{=CWAI_WsReasonGate}Enemy before the gate");
                string threat = new TextObject("{=CWAI_WsFiefThreat}{PERCENT} % threat")
                    .SetTextVariable("PERCENT", fief.ThreatPercent).ToString();
                rows.Add(new WarListRowVM(fief.Name, reason, threat, Fiefs.Hint));
            }
            return rows;
        }

        private List<WarListRowVM> SightingRows(WarSituationView v)
        {
            List<WarListRowVM> rows = new List<WarListRowVM>();
            foreach (SightingRow sighting in v.Sightings)
            {
                string name = string.IsNullOrEmpty(sighting.Name)
                    ? T("{=CWAI_WsUnknownForce}An enemy force")
                    : sighting.Name;
                if (sighting.IsArmy)
                {
                    name = new TextObject("{=CWAI_WsArmyName}{NAME} (army)").SetTextVariable("NAME", name).ToString();
                }
                string age = new TextObject("{=CWAI_WsAge}{HOURS} h ago").SetTextVariable("HOURS", sighting.AgeHours).ToString();
                string strength = new TextObject("{=CWAI_WsStrength}{STRENGTH} strength").SetTextVariable("STRENGTH", sighting.Strength).ToString();
                rows.Add(new WarListRowVM(name, age, strength, Sightings.Hint));
            }
            return rows;
        }

        private List<WarListRowVM> PatrolRows(WarSituationView v)
        {
            List<WarListRowVM> rows = new List<WarListRowVM>();
            foreach (PatrolEntry patrol in v.Patrols)
            {
                string lord = string.IsNullOrEmpty(patrol.LordName) ? T("{=CWAI_WsUnknownLord}A lord") : patrol.LordName;
                string where = string.IsNullOrEmpty(patrol.PortName)
                    ? T("{=CWAI_WsPatrolOpenSea}on a sea lane")
                    : new TextObject("{=CWAI_WsPatrolPort}at {PORT}").SetTextVariable("PORT", patrol.PortName).ToString();
                rows.Add(new WarListRowVM(lord, string.Empty, where, Patrols.Hint));
            }
            return rows;
        }

        private static string Holders(HolderRow row)
        {
            if (row.IsEmpty)
            {
                return T("{=CWAI_WsNoMarshal}Nobody appointed");
            }
            string names = string.Join(", ", row.Names);
            return row.More > 0
                ? new TextObject("{=CWAI_WsHoldersMore}{NAMES} and {COUNT} more")
                    .SetTextVariable("NAMES", names).SetTextVariable("COUNT", row.More).ToString()
                : names;
        }

        private static DefenseRowVM Row(string label, string hint)
        {
            return new DefenseRowVM { Label = T(label), Hint = new HintViewModel(new TextObject(hint)) };
        }

        private static string T(string text)
        {
            return new TextObject(text).ToString();
        }
    }
}
