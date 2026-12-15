using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CoherentWarAI.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TestRig.Harness.Logic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// Health scenario of the long soak (T-0618): measures the garrison size of every AI-owned fief.
    /// The harness calls it twice on this instance, at day 0 (baseline snapshot, listeners registered)
    /// and after the soak (final snapshot, table in the harness log). It never yields a wait step.
    /// </summary>
    public sealed class GarrisonTelemetryScenario : IScenario
    {
        private const int MidDay = 15;
        private const int SampleSlack = 5;
        private const int BracketSlack = 1;
        private const int MaxListed = 10;

        private sealed class Fief
        {
            public Settlement Settlement;
            public string Id;
            public bool IsTown;
            public string OwnerId;
            public int MenDay0;
            public int MenMid = -1;
            public int MenEnd;
            public int Min;
            public int Max;
            public float StrengthDay0;
            public float StrengthMid = -1f;
            public float StrengthEnd;
            public float StrengthMin;
            public float StrengthMax;
            public int SkippedSamples;
            public bool HasSample;
            public bool HasDay0;
            public int LastMen;
            public float LastStrength;
            public bool Besieged;
            public bool OwnerChanged;
            public bool Starving;
        }

        private readonly List<Fief> _fiefs = new List<Fief>();
        private readonly Dictionary<Settlement, Fief> _bySettlement = new Dictionary<Settlement, Fief>();
        private bool _baselineTaken;
        private int _dailyTicks;
        private string _firstException;
        private int _exceptionCount;

        public string Id => "coherentwarai.garrison-telemetry";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!_baselineTaken)
            {
                TakeBaseline(ctx);
            }
            else
            {
                Finish(ctx);
            }

            yield break;
        }

        private void TakeBaseline(IScenarioContext ctx)
        {
            _baselineTaken = true;

            foreach (Settlement settlement in Settlement.All)
            {
                if (!(settlement.IsTown || settlement.IsCastle))
                {
                    continue;
                }

                Clan owner = settlement.OwnerClan;
                if (owner == null || owner == Clan.PlayerClan)
                {
                    continue;
                }

                int men = Men(settlement);
                float strength = Strength(settlement);
                var fief = new Fief
                {
                    Settlement = settlement,
                    Id = settlement.StringId,
                    IsTown = settlement.IsTown,
                    OwnerId = owner.StringId,
                };
                if (HasGarrison(settlement))
                {
                    fief.HasDay0 = true;
                    fief.MenDay0 = men;
                    fief.StrengthDay0 = strength;
                    Record(fief, men, strength);
                }

                _fiefs.Add(fief);
                _bySettlement[settlement] = fief;
            }

            // The listeners run outside any scenario call, where the context may not be usable:
            // an exception is caught, its text kept and reported by a check at the final call.
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () =>
            {
                try
                {
                    OnDailyTick();
                }
                catch (Exception ex)
                {
                    RememberException("daily tick", ex);
                }
            });
            CampaignEvents.OnSiegeEventStartedEvent.AddNonSerializedListener(this, siegeEvent =>
            {
                try
                {
                    Fief fief;
                    if (siegeEvent != null && siegeEvent.BesiegedSettlement != null
                        && _bySettlement.TryGetValue(siegeEvent.BesiegedSettlement, out fief))
                    {
                        fief.Besieged = true;
                    }
                }
                catch (Exception ex)
                {
                    RememberException("siege started", ex);
                }
            });
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this,
                (settlement, openToClaim, newOwner, oldOwner, capturer, detail) =>
                {
                    try
                    {
                        Fief fief;
                        if (settlement != null && _bySettlement.TryGetValue(settlement, out fief))
                        {
                            fief.OwnerChanged = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        RememberException("owner changed", ex);
                    }
                });

            ctx.Check("telemetry.fiefs-found", _fiefs.Count > 0,
                "> 0 AI-owned fortresses tracked", _fiefs.Count.ToString(CultureInfo.InvariantCulture));
            ctx.Log("garrison-telemetry: day-0 snapshot of " + _fiefs.Count + " fiefs (day " + ctx.Day + ")");
        }

        private void RememberException(string where, Exception ex)
        {
            _exceptionCount++;
            if (_firstException == null)
            {
                _firstException = where + ": " + ex.GetType().Name + ": " + ex.Message;
            }
        }

        private void OnDailyTick()
        {
            _dailyTicks++;
            foreach (Fief fief in _fiefs)
            {
                try
                {
                    if (HasGarrison(fief.Settlement))
                    {
                        int men = Men(fief.Settlement);
                        float strength = Strength(fief.Settlement);
                        Record(fief, men, strength);
                        if (_dailyTicks >= MidDay && fief.MenMid < 0)
                        {
                            fief.MenMid = men;
                            fief.StrengthMid = strength;
                        }
                    }
                    else
                    {
                        fief.SkippedSamples++;
                    }

                    if (fief.Settlement.IsUnderSiege)
                    {
                        fief.Besieged = true;
                    }

                    Town town = fief.Settlement.Town;
                    if (town != null && town.FoodStocks <= 0f)
                    {
                        fief.Starving = true;
                    }
                }
                catch (Exception ex)
                {
                    RememberException("daily tick " + fief.Id, ex);
                }
            }
        }

        private static void Record(Fief fief, int men, float strength)
        {
            fief.LastMen = men;
            fief.LastStrength = strength;
            if (!fief.HasSample)
            {
                fief.HasSample = true;
                fief.Min = men;
                fief.Max = men;
                fief.StrengthMin = strength;
                fief.StrengthMax = strength;
                return;
            }

            fief.Min = Math.Min(fief.Min, men);
            fief.Max = Math.Max(fief.Max, men);
            fief.StrengthMin = Math.Min(fief.StrengthMin, strength);
            fief.StrengthMax = Math.Max(fief.StrengthMax, strength);
        }

        private void Finish(IScenarioContext ctx)
        {
            CampaignEvents.DailyTickEvent.ClearListeners(this);
            CampaignEvents.OnSiegeEventStartedEvent.ClearListeners(this);
            CampaignEvents.OnSettlementOwnerChangedEvent.ClearListeners(this);

            int minDay = Math.Max(1, ctx.DaysRequested - BracketSlack);
            ctx.Check("telemetry.bracket", _fiefs.Count > 0 && ctx.Day >= minDay,
                "day-0 snapshot taken before this call and day >= " + minDay + " (days requested " + ctx.DaysRequested + " - " + BracketSlack + ")",
                _fiefs.Count + " fiefs, day " + ctx.Day);
            ctx.Check("telemetry.no-exception", _firstException == null,
                "no exception in the telemetry listeners",
                _firstException == null ? "none" : "first: " + _firstException + ", count: " + _exceptionCount);

            var changes = new List<double>();
            int shrank = 0;
            var offenders = new List<string>();
            int offenderCount = 0;
            int besiegedCount = 0;
            int ownerChangedCount = 0;
            int starvingCount = 0;
            int excusedCount = 0;

            foreach (Fief fief in _fiefs)
            {
                if (HasGarrison(fief.Settlement))
                {
                    fief.MenEnd = Men(fief.Settlement);
                    fief.StrengthEnd = Strength(fief.Settlement);
                    Record(fief, fief.MenEnd, fief.StrengthEnd);
                }
                else
                {
                    // No garrison party now: keep the last sampled value instead of reporting 0.
                    fief.SkippedSamples++;
                    fief.MenEnd = fief.LastMen;
                    fief.StrengthEnd = fief.LastStrength;
                }

                if (fief.Settlement.OwnerClan != null && fief.Settlement.OwnerClan.StringId != fief.OwnerId)
                {
                    fief.OwnerChanged = true;
                }

                if (fief.MenDay0 > 0)
                {
                    changes.Add((fief.MenEnd - fief.MenDay0) * 100.0 / fief.MenDay0);
                    if (fief.MenEnd < fief.MenDay0 * 0.75)
                    {
                        shrank++;
                    }
                }

                int floor = fief.IsTown ? GuardPatrolPlanner.VanillaMinimumTown : GuardPatrolPlanner.VanillaMinimumCastle;
                bool excused = fief.Besieged || fief.OwnerChanged || fief.Starving;
                besiegedCount += fief.Besieged ? 1 : 0;
                ownerChangedCount += fief.OwnerChanged ? 1 : 0;
                starvingCount += fief.Starving ? 1 : 0;
                if (excused && fief.MenDay0 >= floor && fief.Min < floor)
                {
                    excusedCount++;
                }

                if (fief.MenDay0 >= floor && fief.Min < floor && !excused)
                {
                    offenderCount++;
                    if (offenders.Count < MaxListed)
                    {
                        offenders.Add(fief.Id + " (min " + fief.Min + " < " + floor + ")");
                    }
                }

                ctx.Log("garrison-telemetry: " + fief.Id + " " + (fief.IsTown ? "town" : "castle")
                    + " owner=" + fief.OwnerId
                    + " men d0/d15/dN=" + (fief.HasDay0 ? fief.MenDay0.ToString(CultureInfo.InvariantCulture) : "-")
                    + "/" + (fief.MenMid < 0 ? "-" : fief.MenMid.ToString(CultureInfo.InvariantCulture))
                    + "/" + (fief.HasSample ? fief.MenEnd.ToString(CultureInfo.InvariantCulture) : "-")
                    + " min=" + (fief.HasSample ? fief.Min.ToString(CultureInfo.InvariantCulture) : "-")
                    + " max=" + (fief.HasSample ? fief.Max.ToString(CultureInfo.InvariantCulture) : "-")
                    + " str d0/d15/dN=" + (fief.HasDay0 ? F0(fief.StrengthDay0) : "-")
                    + "/" + (fief.StrengthMid < 0f ? "-" : F0(fief.StrengthMid))
                    + "/" + (fief.HasSample ? F0(fief.StrengthEnd) : "-")
                    + " min=" + (fief.HasSample ? F0(fief.StrengthMin) : "-")
                    + " max=" + (fief.HasSample ? F0(fief.StrengthMax) : "-")
                    + (fief.SkippedSamples > 0 ? " nogarrison=" + fief.SkippedSamples : string.Empty)
                    + " flags=" + Flags(fief));
            }

            changes.Sort();
            double median = 0;
            if (changes.Count > 0)
            {
                int mid = changes.Count / 2;
                median = changes.Count % 2 == 1 ? changes[mid] : (changes[mid - 1] + changes[mid]) / 2.0;
            }

            ctx.Log("garrison-telemetry: summary fiefs=" + _fiefs.Count + " shrank>25%=" + shrank
                + " median-change=" + median.ToString("F1", CultureInfo.InvariantCulture) + "% daily-samples=" + _dailyTicks
                + " besieged=" + besiegedCount + " owner-changed=" + ownerChangedCount + " starving=" + starvingCount
                + " floor-excused=" + excusedCount);

            int minSamples = Math.Max(1, ctx.DaysRequested - SampleSlack);
            ctx.Check("telemetry.sampled", _dailyTicks >= minSamples,
                ">= " + minSamples + " daily samples (days requested " + ctx.DaysRequested + " - " + SampleSlack + ")",
                _dailyTicks + " daily samples");

            string actual = offenderCount == 0
                ? "none"
                : offenderCount + " fief(s): " + string.Join(", ", offenders) + (offenderCount > MaxListed ? ", ..." : string.Empty);
            ctx.Check("telemetry.floor", offenderCount == 0,
                "no fief that started at or above its vanilla minimum (castle " + GuardPatrolPlanner.VanillaMinimumCastle
                + ", town " + GuardPatrolPlanner.VanillaMinimumTown + ") fell below it, unless besieged, captured or starving",
                actual);
        }

        private static string Flags(Fief fief)
        {
            var sb = new StringBuilder();
            if (fief.Besieged)
            {
                sb.Append("besieged,");
            }

            if (fief.OwnerChanged)
            {
                sb.Append("owner-changed,");
            }

            if (fief.Starving)
            {
                sb.Append("starving,");
            }

            return sb.Length == 0 ? "-" : sb.ToString(0, sb.Length - 1);
        }

        private static string F0(float value)
        {
            return value.ToString("F0", CultureInfo.InvariantCulture);
        }

        private static bool HasGarrison(Settlement settlement)
        {
            return settlement.Town?.GarrisonParty != null;
        }

        private static int Men(Settlement settlement)
        {
            var roster = settlement.Town?.GarrisonParty?.MemberRoster;
            return roster != null ? roster.TotalManCount : 0;
        }

        private static float Strength(Settlement settlement)
        {
            var party = settlement.Town?.GarrisonParty;
            return party != null ? party.Party.CalculateCurrentStrength() : 0f;
        }
    }
}
