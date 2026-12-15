using System;
using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>A command domain's holders for display: the first names and how many more there are.</summary>
    public sealed class HolderRow
    {
        public readonly List<string> Names = new List<string>();
        public int More;
        public bool IsEmpty { get { return Names.Count == 0; } }
    }

    public sealed class FiefRow
    {
        public string Name;
        public FiefThreatReason Reason;
        public int ThreatPercent;
    }

    public sealed class SightingRow
    {
        public string Name;
        public bool IsArmy;
        public int Strength;
        public int AgeHours;
    }

    /// <summary>The window content as display rows. Empty lists mean "show the empty-state text".</summary>
    public sealed class WarSituationView
    {
        public int ThreatPercent;
        public int LordCount;
        public int AttackersAllowed;
        public string PrimaryEnemy;
        public HolderRow Offense = new HolderRow();
        public HolderRow Defense = new HolderRow();
        public HolderRow Naval = new HolderRow();
        public List<FiefRow> Fiefs = new List<FiefRow>();
        public int MoreFiefs;
        public List<SightingRow> Sightings = new List<SightingRow>();
        public int MoreSightings;
        public List<PatrolEntry> Patrols = new List<PatrolEntry>();
        public int MorePatrols;
    }

    /// <summary>
    /// Engine-free planning for the war situation window: ordering, caps and rounding of the
    /// snapshot, so the view model only has to attach text. Uses only <c>System</c>.
    /// </summary>
    public static class WarSituationPlanner
    {
        public const int MaxHolderNames = 3;
        public const int MaxFiefRows = 6;
        public const int MaxSightingRows = 6;
        public const int MaxPatrolRows = 4;

        public static WarSituationView Plan(WarSituationSnapshot snapshot)
        {
            WarSituationView view = new WarSituationView();
            if (snapshot == null)
            {
                return view;
            }

            view.ThreatPercent = Percent(snapshot.ThreatShare);
            view.LordCount = Math.Max(0, snapshot.LordCount);
            view.AttackersAllowed = Math.Max(0, Math.Min(snapshot.AttackersAllowed, view.LordCount));
            view.PrimaryEnemy = string.IsNullOrEmpty(snapshot.PrimaryEnemy) ? null : snapshot.PrimaryEnemy;

            Fill(view.Offense, snapshot.OffenseHolders);
            Fill(view.Defense, snapshot.DefenseHolders);
            Fill(view.Naval, snapshot.NavalHolders);

            if (snapshot.ThreatenedFiefs != null)
            {
                List<ThreatenedFief<string>> sorted = new List<ThreatenedFief<string>>(snapshot.ThreatenedFiefs);
                ThreatenedFiefs.SortByUrgency(sorted);
                for (int i = 0; i < sorted.Count && i < MaxFiefRows; i++)
                {
                    view.Fiefs.Add(new FiefRow
                    {
                        Name = sorted[i].Fief,
                        Reason = sorted[i].Reason,
                        ThreatPercent = Percent(sorted[i].Threat)
                    });
                }
                view.MoreFiefs = Math.Max(0, sorted.Count - MaxFiefRows);
            }

            if (snapshot.Sightings != null)
            {
                List<KnownSighting> newest = new List<KnownSighting>(snapshot.Sightings);
                // Newest first; equal ages keep the larger force first.
                newest.Sort((a, b) =>
                {
                    int byAge = Finite(a.AgeHours).CompareTo(Finite(b.AgeHours));
                    return byAge != 0 ? byAge : Finite(b.Strength).CompareTo(Finite(a.Strength));
                });
                for (int i = 0; i < newest.Count && i < MaxSightingRows; i++)
                {
                    view.Sightings.Add(new SightingRow
                    {
                        Name = newest[i].Name,
                        IsArmy = newest[i].IsArmy,
                        Strength = (int)Math.Round(Math.Max(0f, Finite(newest[i].Strength))),
                        AgeHours = (int)Math.Round(Math.Max(0f, Finite(newest[i].AgeHours)))
                    });
                }
                view.MoreSightings = Math.Max(0, newest.Count - MaxSightingRows);
            }

            if (snapshot.Patrols != null)
            {
                for (int i = 0; i < snapshot.Patrols.Count && i < MaxPatrolRows; i++)
                {
                    view.Patrols.Add(snapshot.Patrols[i]);
                }
                view.MorePatrols = Math.Max(0, snapshot.Patrols.Count - MaxPatrolRows);
            }

            return view;
        }

        /// <summary>0..1 share to a whole percent, clamped; NaN reads as 0.</summary>
        public static int Percent(float share)
        {
            return (int)Math.Round(Math.Max(0f, Math.Min(1f, Finite(share))) * 100f, MidpointRounding.AwayFromZero);
        }

        private static float Finite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : value;
        }

        private static void Fill(HolderRow row, List<string> names)
        {
            if (names == null)
            {
                return;
            }
            HashSet<string> seen = new HashSet<string>();
            foreach (string name in names)
            {
                if (string.IsNullOrEmpty(name) || !seen.Add(name))
                {
                    continue;
                }
                if (row.Names.Count < MaxHolderNames)
                {
                    row.Names.Add(name);
                }
                else
                {
                    row.More++;
                }
            }
        }
    }
}
