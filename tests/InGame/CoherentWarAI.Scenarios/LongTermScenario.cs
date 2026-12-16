using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TestRig.Harness.Logic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// Long-term telemetry (T-0632): does the mod make the campaign AI wage war more coherently than
    /// vanilla? One health scenario in several variants (see <see cref="LongTermVariants"/>).
    /// Day 0: proves the variant is in force (one line with every bool setting, one check), registers the
    /// <see cref="LongTermRecorder"/> listeners and writes the map. The recorder writes its "lt1" lines through
    /// the captured context's Log until the final call, which checks that no listener threw and writes the totals.
    /// Format: tests/InGame/README.md.
    /// </summary>
    public abstract class LongTermScenario : IScenario
    {
        private LongTermRecorder _recorder;
        private bool _day0Done;

        protected abstract LongTermVariant Variant { get; }

        public string Id => LongTermVariants.Id(Variant);

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!_day0Done)
            {
                Day0(ctx);
            }
            else
            {
                Finish(ctx);
            }

            yield break;
        }

        private void Day0(IScenarioContext ctx)
        {
            _day0Done = true;
            CheckVariant(ctx, "lt.variant");
            ctx.Check("lt.ai-guard", Campaign.Current.Models.MobilePartyAIModel is NavalInitiativeGuardModel, "naval crash guard in place",
                Campaign.Current.Models.MobilePartyAIModel.GetType().Name);

            // ctx.Log forwards to the harness log without a state test, so listeners may keep using the
            // day-0 context (verified in ScenarioRunner.Context.Log); only ctx.Check is closed after the call.
            _recorder = new LongTermRecorder(ctx.Log);
            _recorder.Start();
            ctx.Check("lt.map", _recorder.FortCount > 0, "> 0 fortifications recorded", _recorder.FortCount + " fortifications");
            ctx.Log("lt1 start variant=" + LongTermVariants.Name(Variant) + " forts=" + _recorder.FortCount
                + " days=" + ctx.DaysRequested + " unit_per_hour=" + LongTermRecorder.UnitsPerHour.ToString("F1", CultureInfo.InvariantCulture));
        }

        private void CheckVariant(IScenarioContext ctx, string checkId)
        {
            Dictionary<string, bool> actual = ReadBools(CoherentWarAISettings.Current);
            var sb = new StringBuilder("lt1 settings variant=" + LongTermVariants.Name(Variant));
            var names = new List<string>(actual.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string name in names)
            {
                sb.Append(' ').Append(name).Append('=').Append(actual[name] ? '1' : '0');
            }

            ctx.Log(sb.ToString());
            ctx.Log(Values(CoherentWarAISettings.Current));

            List<string> bad = LongTermVariants.Mismatches(Variant, actual, ScenariosSubModule.CodeDefaults());
            string how = ScenariosSubModule.Applied
                ? "applied by " + ScenariosSubModule.AppliedBy + " after " + ScenariosSubModule.AppliedAfterTries + " tries"
                : "not applied" + (ScenariosSubModule.Problem == null ? string.Empty : " (" + ScenariosSubModule.Problem + ")");
            ctx.Check(checkId, bad.Count == 0 && ScenariosSubModule.Variant == Variant,
                "settings of variant " + LongTermVariants.Name(Variant) + " in force (run.cfg variant " + LongTermVariants.Name(ScenariosSubModule.Variant) + ")",
                bad.Count == 0 ? "match, " + how : "mismatch: " + string.Join(",", bad) + "; " + how);
        }

        /// <summary>Every number of the settings, so a value inherited from a saved MCM page would show.</summary>
        private static string Values(CoherentWarAISettings settings)
        {
            var parts = new List<string>();
            foreach (FieldInfo f in typeof(CoherentWarAISettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType == typeof(int) || f.FieldType == typeof(float) || f.FieldType == typeof(double))
                {
                    parts.Add(f.Name + "=" + Convert.ToString(f.GetValue(settings), CultureInfo.InvariantCulture));
                }
            }

            parts.Sort(StringComparer.Ordinal);
            return "lt1 values " + string.Join(" ", parts);
        }

        private static Dictionary<string, bool> ReadBools(object settings)
        {
            var result = new Dictionary<string, bool>();
            Type type = settings.GetType();
            foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType == typeof(bool))
                {
                    result[f.Name] = (bool)f.GetValue(settings);
                }
            }

            foreach (PropertyInfo p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.PropertyType == typeof(bool) && p.CanRead && p.GetIndexParameters().Length == 0)
                {
                    result[p.Name] = (bool)p.GetValue(settings, null);
                }
            }

            return result;
        }

        private void Finish(IScenarioContext ctx)
        {
            // The mod re-reads the MCM page during the campaign, so the variant must still hold at the end.
            CheckVariant(ctx, "lt.variant-end");
            if (_recorder == null)
            {
                ctx.Check("lt.recorder", false, "recorder started at day 0", "none");
                return;
            }

            _recorder.Stop();
            ctx.Check("lt.no-exception", _recorder.ExceptionCount == 0, "no exception in the recorder listeners",
                _recorder.ExceptionCount == 0 ? "none" : "first: " + _recorder.FirstException + ", count: " + _recorder.ExceptionCount);
            int minTicks = Math.Max(1, ctx.DaysRequested - 5);
            ctx.Check("lt.sampled", _recorder.DailyTicks >= minTicks, ">= " + minTicks + " daily samples (days requested " + ctx.DaysRequested + " - 5)",
                _recorder.DailyTicks + " daily samples");
        }
    }

    public sealed class LongTermOnScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.On;
    }

    public sealed class LongTermOffScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.Off;
    }

    public sealed class LongTermNoDrillScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.NoDrill;
    }

    public sealed class LongTermNoPostureScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.NoPosture;
    }

    public sealed class LongTermNoDoctrineScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.NoDoctrine;
    }

    public sealed class LongTermNoPostureNoDoctrineScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.NoPostureNoDoctrine;
    }

    public sealed class LongTermOnlyPostureScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.OnlyPosture;
    }

    public sealed class LongTermOnlyDoctrineScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.OnlyDoctrine;
    }

    public sealed class LongTermOnlyOrdersScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.OnlyOrders;
    }

    public sealed class LongTermOnlyScoringScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.OnlyScoring;
    }

    public sealed class LongTermOnlyFiefsScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.OnlyFiefs;
    }

    public sealed class LongTermOnlyBanditsScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.OnlyBandits;
    }

    public sealed class LongTermNoOrdersScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.NoOrders;
    }

    public sealed class LongTermNoScoringScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.NoScoring;
    }

    public sealed class LongTermNoFiefsScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.NoFiefs;
    }

    public sealed class LongTermNoBanditsScenario : LongTermScenario
    {
        protected override LongTermVariant Variant => LongTermVariant.NoBandits;
    }
}
