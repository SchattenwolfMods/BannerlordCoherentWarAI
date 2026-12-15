using System;
using System.Collections.Generic;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Settings;
using CoherentWarAI.UI.DefensePanel;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace CoherentWarAI.Behaviors
{
    /// <summary>
    /// Defense panel (slice G3): the "Defense" menu entry in the keep and castle menus of
    /// player fiefs, and the per-fief patrol on/off choice.
    ///
    /// The choice is stored as two settlement-id lists (explicitly on, explicitly off),
    /// because <c>List&lt;string&gt;</c> is a container vanilla registers as saveable and
    /// <c>Dictionary&lt;string, bool&gt;</c> is not. A fief in neither list follows the
    /// MCM default <see cref="CoherentWarAISettings.PlayerFiefPatrolDefault"/>.
    /// </summary>
    public class DefensePanelBehavior : CampaignBehaviorBase
    {
        private const string KeepMenuId = "town_keep";
        private const string CastleMenuId = "castle";
        private const string AnchorOptionId = "manage_garrison";
        private const string OptionId = "cwai_defense";

        private List<string> _patrolOn = new List<string>();
        private List<string> _patrolOff = new List<string>();

        public override void RegisterEvents()
        {
            // After all OnSessionLaunched listeners: vanilla adds its menu options there, and
            // ours has to find "manage_garrison" to sit right behind it.
            CampaignEvents.OnAfterSessionLaunchedEvent.AddNonSerializedListener(this, AddMenuOptions);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("cwai_patrol_on", ref _patrolOn);
            dataStore.SyncData("cwai_patrol_off", ref _patrolOff);
            if (_patrolOn == null)
            {
                _patrolOn = new List<string>();
            }
            if (_patrolOff == null)
            {
                _patrolOff = new List<string>();
            }
        }

        /// <summary>
        /// Whether the player's fief sends out guard patrols: the explicit choice, else the
        /// MCM default. False for fiefs that are not the player clan's.
        /// </summary>
        public static bool IsPlayerPatrolEnabled(Settlement settlement)
        {
            if (!IsPlayerFief(settlement))
            {
                return false;
            }
            DefensePanelBehavior self = Campaign.Current?.GetCampaignBehavior<DefensePanelBehavior>();
            string id = settlement.StringId;
            if (self != null)
            {
                if (self._patrolOn.Contains(id))
                {
                    return true;
                }
                if (self._patrolOff.Contains(id))
                {
                    return false;
                }
            }
            return CoherentWarAISettings.Current?.PlayerFiefPatrolDefault ?? false;
        }

        public static void SetPlayerPatrolEnabled(Settlement settlement, bool enabled)
        {
            DefensePanelBehavior self = Campaign.Current?.GetCampaignBehavior<DefensePanelBehavior>();
            if (self == null || settlement == null)
            {
                return;
            }
            string id = settlement.StringId;
            self._patrolOn.Remove(id);
            self._patrolOff.Remove(id);
            (enabled ? self._patrolOn : self._patrolOff).Add(id);
        }

        private static bool IsPlayerFief(Settlement settlement)
        {
            return settlement != null && settlement.OwnerClan != null && settlement.OwnerClan == Clan.PlayerClan;
        }

        private void AddMenuOptions(CampaignGameStarter starter)
        {
            try
            {
                AddOption(starter, KeepMenuId);
                AddOption(starter, CastleMenuId);
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DefensePanel.AddMenuOptions", exception);
            }
        }

        private static void AddOption(CampaignGameStarter starter, string menuId)
        {
            // Insert behind vanilla's option; AddGameMenuOption appends for index -1, which would
            // land behind the menu's leave option, so that is only the fallback when the anchor
            // is missing (another mod removed it).
            int index = -1;
            int position = 0;
            foreach (GameMenuOption option in starter.GetPresumedGameMenu(menuId).MenuOptions)
            {
                position++;
                if (option.IdString == AnchorOptionId)
                {
                    index = position;
                    break;
                }
            }
            if (index < 0)
            {
                WarAiLog.Write("Panel", "anchor option " + AnchorOptionId + " not found in " + menuId + ", appended");
            }

            starter.AddGameMenuOption(menuId, OptionId, "{=CWAI_DefenseMenu}Defense",
                OnCondition, OnConsequence, false, index);
        }

        private static bool OnCondition(MenuCallbackArgs args)
        {
            try
            {
                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                Settlement settlement = Settlement.CurrentSettlement;
                if (settings == null || !settings.EnableDefensePanel || !IsPlayerFief(settlement))
                {
                    return false;
                }
                args.optionLeaveType = GameMenuOption.LeaveType.Manage;
                args.Tooltip = new TextObject("{=CWAI_DefenseMenuHint}Threat, garrison against known enemies, target size and patrol of this fief.");
                return true;
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DefensePanel.OnCondition", exception);
                return false;
            }
        }

        private static void OnConsequence(MenuCallbackArgs args)
        {
            DefensePanelLauncher.Open(Settlement.CurrentSettlement);
        }
    }
}
