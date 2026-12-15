using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using CoherentWarAI.Settings;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// Loads this module's DLL so the harness finds the <c>IScenario</c> implementations by reflection.
    /// Also puts a long-term variant (T-0632, run.cfg <c>health=coherentwarai.longterm-*</c>) in force:
    /// it sets the in-memory properties of the MCM page (never saved to disk) before the campaign
    /// starts, so CoherentWarAI reads them in its InitializeGameStarter. Without a longterm id in
    /// run.cfg only the detailed decision log is switched on, because the suites' checks parse it.
    /// The long-term on/off variants keep the compact log, the one players get.
    /// </summary>
    public class ScenariosSubModule : MBSubModuleBase
    {
        private const int MaxTries = 2000;

        private bool _done;
        private int _tries;

        /// <summary>Variant picked from run.cfg at load (None when not a long-term run).</summary>
        public static LongTermVariant Variant { get; private set; }

        /// <summary>True once the MCM page was changed.</summary>
        public static bool Applied { get; private set; }

        /// <summary>Hook that did the work (null when not applied) and number of attempts before.</summary>
        public static string AppliedBy { get; private set; }

        public static int AppliedAfterTries { get; private set; }

        /// <summary>Why nothing was applied (null when fine).</summary>
        public static string Problem { get; private set; }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            try
            {
                Variant = LongTermVariants.FromRunConfig(ReadRunConfig());
            }
            catch (Exception e)
            {
                _done = true;
                Problem = "read run.cfg: " + e.Message;
            }
        }

        // MCM registers its settings in its own OnBeforeInitialModuleScreenSetAsRoot, and this module
        // loads after MCM (dependency chain), so Instance is normally available here, long before the
        // harness starts the campaign from OnApplicationTick. The tick hook is the retry.
        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            TryApply("before-initial-screen");
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            TryApply("application-tick");
        }

        // This module loads last, so the guard wraps the party AI of the game, NavalDLC and every mod.
        protected override void InitializeGameStarter(Game game, IGameStarter starterObject)
        {
            base.InitializeGameStarter(game, starterObject);
            var campaignStarter = starterObject as CampaignGameStarter;
            if (Variant != LongTermVariant.None && campaignStarter != null)
            {
                AiCrashGuardModel.Reset();
                campaignStarter.AddModel<MobilePartyAIModel>(new AiCrashGuardModel());
            }
        }

        private void TryApply(string hook)
        {
            if (_done)
            {
                return;
            }

            _tries++;
            try
            {
                CoherentWarAIMcmSettings page = CoherentWarAIMcmSettings.Instance;
                if (page == null)
                {
                    if (_tries >= MaxTries)
                    {
                        _done = true;
                        Problem = "CoherentWarAIMcmSettings.Instance stayed null for " + _tries + " tries";
                    }

                    return;
                }

                if (Variant != LongTermVariant.None)
                {
                    ResetToDefaults(page);
                    SetSwitches(page);

                    // Not exposed on the MCM page and not an Enable*/Show* name, but it changes target
                    // scores (Visibility weight) with every other switch off; the off side must be vanilla.
                    CoherentWarAISettings.Current.CountNearbyDefenders = Variant != LongTermVariant.Off;
                }

                page.DetailedDecisionLog = LongTermVariants.DetailedLog(Variant);

                page.Apply(CoherentWarAISettings.Current);
                Applied = true;
                AppliedBy = hook;
                AppliedAfterTries = _tries;
                _done = true;
            }
            catch (Exception e)
            {
                Problem = hook + ": " + e.GetType().Name + ": " + e.Message;
                _done = true;
            }
        }

        /// <summary>Puts every value of the page back to its default, so nothing saved on the PC leaks into a long-term run.</summary>
        private static void ResetToDefaults(CoherentWarAIMcmSettings page)
        {
            var fresh = new CoherentWarAIMcmSettings();
            foreach (PropertyInfo property in typeof(CoherentWarAIMcmSettings).GetProperties(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                bool isValue = property.PropertyType == typeof(bool) || property.PropertyType == typeof(int) || property.PropertyType == typeof(float);
                if (isValue && property.CanRead && property.CanWrite)
                {
                    property.SetValue(page, property.GetValue(fresh, null), null);
                }
            }
        }

        private static void SetSwitches(CoherentWarAIMcmSettings page)
        {
            Dictionary<string, bool> defaults = CodeDefaults();
            foreach (PropertyInfo property in typeof(CoherentWarAIMcmSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                bool def;
                if (property.PropertyType == typeof(bool) && property.CanWrite && LongTermVariants.IsSwitch(property.Name)
                    && defaults.TryGetValue(property.Name, out def))
                {
                    property.SetValue(page, LongTermVariants.ExpectedSwitch(Variant, property.Name, def), null);
                }
            }
        }

        /// <summary>Bool fields of a fresh CoherentWarAISettings: the defaults of the code.</summary>
        internal static Dictionary<string, bool> CodeDefaults()
        {
            var result = new Dictionary<string, bool>();
            var fresh = new CoherentWarAISettings();
            foreach (FieldInfo field in typeof(CoherentWarAISettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (field.FieldType == typeof(bool))
                {
                    result[field.Name] = (bool)field.GetValue(fresh);
                }
            }

            return result;
        }

        private static string ReadRunConfig()
        {
            // Same place the harness reads: <Documents>\Mount and Blade II Bannerlord\TestRig\harness\run.cfg
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Mount and Blade II Bannerlord", "TestRig", "harness", "run.cfg");
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        }
    }
}
