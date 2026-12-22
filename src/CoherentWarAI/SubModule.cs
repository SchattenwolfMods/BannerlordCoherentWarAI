using CoherentWarAI.Behaviors;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Models;
using CoherentWarAI.Settings;
using CoherentWarAI.UI.DefensePanel;
using CoherentWarAI.UI.WarSituation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CoherentWarAI
{
    public class SubModule : MBSubModuleBase
    {
        /// <summary>
        /// Writes out whatever is still buffered. Log lines are flushed on daily and
        /// weekly ticks, so quitting mid-day - the normal case - would otherwise
        /// discard everything since the last one, including the very lines a player
        /// was collecting when they decided to stop and look at them.
        ///
        /// Also drops the posture registry and marshal set: they are static, so
        /// they would otherwise keep the finished campaign's parties - and through
        /// them its whole object graph - alive in the main menu.
        /// </summary>
        public override void OnGameEnd(Game game)
        {
            base.OnGameEnd(game);
            DefensePanelLauncher.Close();
            WarSituationLauncher.Close();
            // Quitting mid-day must not lose the day's counters: write them as a partial block.
            if (game.GameType is Campaign && WarAiLog.FilePath != null)
            {
                DaySummaryBehavior.WriteBlock(true);
            }
            // Quitting mid-week must not lose what the compact log has collected so far.
            WarAiLog.WriteDigest();
            WarAiLog.Flush();
            // After the day block and digest above, which still read some of this state.
            WarPostureBehavior.ResetCampaignState();
            BorderDrillBehavior.ResetCampaignState();
            CommandBehavior.ResetCampaignState();
            SightingNetworkBehavior.ResetCampaignState();
            WarCoordinatorBehavior.ResetCampaignState();
            GuardPatrolBehavior.ResetCampaignState();
            ChokepointMapBehavior.ResetCampaignState();
            MapMarkerBehavior.ResetCampaignState();
            CoherentPartyWageModel.ResetCampaignState();
            WarAiStats.ResetForNewCampaign();
            WarAiStats.ResetContention();
        }

        /// <summary>Runs before the main menu, so before the player can change and save the options.</summary>
        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            PostureDefaultMigrationStep.Detect();
        }

        /// <summary>Per-frame: lets the defense panel and the war situation window see Esc while open.</summary>
        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            DefensePanelLauncher.Tick();
            WarSituationLauncher.Tick();
            WarSituationMapView.EnsureRegistered(dt);
            MapMarkerBehavior.EnsureRegistered(dt);
        }

        protected override void InitializeGameStarter(Game game, IGameStarter gameStarterObject)
        {
            base.InitializeGameStarter(game, gameStarterObject);

            if (game.GameType is Campaign && gameStarterObject is CampaignGameStarter campaignStarter)
            {
                // Take the configured values before anything reads them.
                CoherentWarAIMcmSettings.Instance?.Apply(CoherentWarAISettings.Current);

                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                WarAiLog.Enabled = settings.EnableLogging;
                WarAiLog.VerboseScoring = settings.VerboseScoreLogging;
                WarAiLog.Diagnostics = settings.DetailedDecisionLog;
                WarAiLog.Start();
                SessionHeader.Write();
                PostureDefaultMigrationStep.Report();
                WarAiLog.Write("Init", "CoherentWarAI active. Target de-greed: " + settings.EnableTargetDeGreed
                    + ", defensive posture: " + settings.EnableFixedRoles
                    + ", hysteresis: " + settings.EnableCommitmentHysteresis
                    + ", garrisons: " + settings.EnableGarrisonThreatAwareness
                    + ", route analysis: " + settings.EnableChokepointAnalysis
                    + ", coordination: " + settings.EnableCoordination
                    + ", marshal doctrine: " + settings.EnableMarshalDoctrine
                    + ", chain of command: " + settings.EnableChainOfCommand
                    + ", detailed log: " + settings.DetailedDecisionLog);

                // Last-registered model wins; we extend the default and call base,
                // so any other TargetScoreCalculatingModel already registered keeps
                // working through the vanilla chain.
                campaignStarter.AddModel(new CoherentTargetScoreModel());
                campaignStarter.AddModel(new CoherentGarrisonModel());
                campaignStarter.AddModel(new CoherentDailyTroopXpBonusModel());
                campaignStarter.AddModel(new CoherentPartyWageModel());
                campaignStarter.AddModel(new CoherentArmyManagementModel());
                if (NavalInitiativeGuardModel.IsNeeded(campaignStarter.Models))
                {
                    campaignStarter.AddModel(new NavalInitiativeGuardModel());
                }

                // Registered in reverse of the order they must run in: the engine
                // prepends event listeners, so the last one registered fires first.
                // Settings must be applied before anything reads them, so settings
                // sync is registered last.
                // Registered first, so it runs last: the day summary closes the daily tick chain.
                campaignStarter.AddBehavior(new DaySummaryBehavior());
                campaignStarter.AddBehavior(new DefensePanelBehavior());
                campaignStarter.AddBehavior(new OutcomeLogBehavior());
                campaignStarter.AddBehavior(new EncounterLogBehavior());
                campaignStarter.AddBehavior(new GuardPatrolBehavior());
                campaignStarter.AddBehavior(new BanditHuntBehavior());
                campaignStarter.AddBehavior(new SightingNetworkBehavior());
                campaignStarter.AddBehavior(new WarMessageBehavior());
                // Registered before WarPostureBehavior so it runs AFTER it (reverse
                // registration, see the comment below): it consumes the Offense
                // holders WarPostureBehavior.AppointMarshals publishes this same tick.
                campaignStarter.AddBehavior(new CommandBehavior());
                campaignStarter.AddBehavior(new WarPostureBehavior());
                campaignStarter.AddBehavior(new WarCoordinatorBehavior());
                campaignStarter.AddBehavior(new ChokepointMapBehavior());
                campaignStarter.AddBehavior(new BorderDrillBehavior());
                campaignStarter.AddBehavior(new MapMarkerBehavior());
                campaignStarter.AddBehavior(new SettingsSyncBehavior());
            }
        }
    }
}

