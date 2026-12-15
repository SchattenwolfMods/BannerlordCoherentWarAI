using CoherentWarAI.Settings;
using TaleWorlds.MountAndBlade;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// Loads this module's DLL so the harness discovers the <c>IScenario</c> implementations in it
    /// by reflection, and switches the mod's detailed decision log on for every rig campaign.
    /// </summary>
    public class ScenariosSubModule : MBSubModuleBase
    {
        private bool _detailedLogOn;

        /// <summary>
        /// The rig's suites parse the detailed log (daily tables, every order); the default compact log
        /// has no such lines. Run before the harness starts the campaign (it does that from its application
        /// tick, after arming itself in this same initial-state pass), so before CoherentWarAI's
        /// InitializeGameStarter copies the MCM page into the settings the log reads.
        /// </summary>
        public override void OnInitialState()
        {
            base.OnInitialState();
            EnableDetailedLog();
        }

        /// <summary>Retries until the MCM page exists, in case it was not registered yet at the initial state.</summary>
        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            if (!_detailedLogOn)
            {
                EnableDetailedLog();
            }
        }

        private void EnableDetailedLog()
        {
            CoherentWarAIMcmSettings page = CoherentWarAIMcmSettings.Instance;
            if (page == null)
            {
                return;
            }

            // THE ONE LINE: in memory only, never saved to the player's MCM file. Remove it (and the
            // retry above) for a one-off run that checks the compact default log. See tests/InGame/README.md.
            page.DetailedDecisionLog = true;
            _detailedLogOn = true;
        }
    }
}
