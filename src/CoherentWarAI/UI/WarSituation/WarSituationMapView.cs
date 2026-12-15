using System;
using CoherentWarAI.Diagnostics;
using SandBox.View.Map;
using TaleWorlds.CampaignSystem;
using TaleWorlds.InputSystem;
using TaleWorlds.ScreenSystem;

namespace CoherentWarAI.UI.WarSituation
{
    /// <summary>
    /// Opens and closes the war situation window on the configured key. A bare MapView with no
    /// layer of its own: it only polls the map's input in the map update, so it adds nothing
    /// to the screen and cannot clash with other mods' views. The window itself is an own layer
    /// owned by <see cref="WarSituationLauncher"/>.
    /// </summary>
    public class WarSituationMapView : MapView
    {
        /// <summary>Real seconds between checks that the map screen carries the view.</summary>
        private const float RegisterCheckIntervalSeconds = 1f;

        private static float _sinceRegisterCheck;

        /// <summary>
        /// Adds the view to the map screen once it exists. Driven by the application tick, not by
        /// the campaign tick: that one stops while time is stopped (a freshly loaded save starts
        /// paused), and the key must work then. Does nothing without a campaign or a ready map,
        /// and never adds a second view.
        /// </summary>
        public static void EnsureRegistered(float dt)
        {
            _sinceRegisterCheck += dt;
            if (_sinceRegisterCheck < RegisterCheckIntervalSeconds)
            {
                return;
            }
            _sinceRegisterCheck = 0f;
            try
            {
                MapScreen screen = MapScreen.Instance;
                if (Campaign.Current == null || screen == null || !screen.IsReady)
                {
                    return;
                }
                if (screen.GetMapView<WarSituationMapView>() == null)
                {
                    screen.AddMapView<WarSituationMapView>();
                    WarAiLog.Write("WarSituation", "window key attached to the map screen");
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("WarSituation.Register", exception);
            }
        }

        protected override void OnMapScreenUpdate(float dt)
        {
            base.OnMapScreenUpdate(dt);
            try
            {
                InputKey key = WarSituationLauncher.ConfiguredKey();
                if (key == InputKey.Invalid || MapScreen == null || !MapIsFree())
                {
                    return;
                }
                // A modified key belongs to a vanilla or other binding (Ctrl+H, Shift+H, Alt+H).
                if (MapScreen.Input.IsShiftDown() || MapScreen.Input.IsControlDown() || MapScreen.Input.IsAltDown())
                {
                    return;
                }
                if (MapScreen.Input.IsKeyPressed(key))
                {
                    WarSituationLauncher.Toggle();
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("WarSituation.MapView", exception);
            }
        }

        /// <summary>
        /// The map owns the keyboard: it is the top screen with the focus, and none of the states
        /// vanilla checks before its own map hotkeys is active (army management, battle
        /// simulation, cheats, overlay context menu, popups, encyclopedia, escape menu).
        /// </summary>
        private bool MapIsFree()
        {
            return ScreenManager.TopScreen == MapScreen
                && ScreenManager.FocusedLayer == MapScreen.SceneLayer
                && !MapScreen.IsEscapeMenuOpened
                && !MapScreen.IsInBattleSimulation
                && !MapScreen.IsInArmyManagement
                && !MapScreen.IsInTownManagement
                && !MapScreen.IsInHideoutTroopManage
                && !MapScreen.IsInRecruitment
                && !MapScreen.IsInCampaignOptions
                && !MapScreen.IsMarriageOfferPopupActive
                && !MapScreen.IsHeirSelectionPopupActive
                && !MapScreen.IsMapIncidentActive
                && !MapScreen.IsMapCheatsActive
                && !MapScreen.IsOverlayContextMenuEnabled
                && !(MapScreen.EncyclopediaScreenManager?.IsEncyclopediaOpen ?? false);
        }

        protected override void OnFinalize()
        {
            base.OnFinalize();
            WarSituationLauncher.Close();
        }
    }
}
