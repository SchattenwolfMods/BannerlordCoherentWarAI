using System.Collections.Generic;
using System.Reflection;
using CoherentWarAI.Behaviors;
using CoherentWarAI.UI.DefensePanel;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.MountAndBlade.GauntletUI.Widgets;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// G3: the defense panel. Makes sure the player clan owns a castle, enters it, runs the
    /// consequence of the registered <c>cwai_defense</c> menu option (the player entry point),
    /// waits for the panel's own Gauntlet layer, walks the widget tree (title, every section,
    /// toggle, hints), clicks the patrol toggle widget and checks the stored value, closes the
    /// panel by clicking the footer button, reopens it and closes it through the launcher's Esc
    /// path (the harness has no synthetic key event, so the test calls the hook Tick uses). After
    /// each close the time lock must be gone and the time mode restored. Restores owner and
    /// position afterwards.
    /// </summary>
    public sealed class DefensePanelScenario : IScenario
    {
        private const string OptionId = "cwai_defense";
        private const string LayerName = "CoherentWarAI_DefensePanel";
        private const int WaitTicks = 60;

        // Fixed hints in the prefab: five rows (threat, own, enemy, target, drill), no-enemies,
        // more-enemies, reason, wage, advice, patrol toggle, patrol status, footer close button,
        // corner close button. Every listed enemy row carries one more (the enemies hint).
        private const int FixedHints = 5 + 2 + 1 + 1 + 1 + 1 + 1 + 2;

        private static readonly string[] SectionIds =
        {
            "CwaiSectionThreat", "CwaiSectionGarrison", "CwaiSectionTarget",
            "CwaiSectionAdvice", "CwaiSectionPatrol", "CwaiSectionDrill",
        };

        public string Id => "coherentwarai.defense-panel";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            Campaign campaign = Campaign.Current;
            ctx.Check("setup.campaign", campaign != null, "Campaign.Current != null", campaign != null ? "ok" : "null");
            if (campaign == null || Hero.MainHero == null)
            {
                yield break;
            }

            foreach (ScenarioStep step in ScenarioWaits.WaitForMap())
            {
                yield return step;
            }
            bool mapReady = ScenarioWaits.IsMapReady();
            ctx.Check("setup.map-ready", mapReady, "map screen ready before acting", mapReady ? "ok" : "not ready");
            if (!mapReady)
            {
                yield break;
            }

            Settlement castle = null;
            foreach (Settlement candidate in Settlement.All)
            {
                if (candidate.IsCastle && candidate.OwnerClan == Clan.PlayerClan)
                {
                    castle = candidate;
                    break;
                }
            }

            Hero previousOwner = null;
            bool granted = false;
            if (castle == null)
            {
                foreach (Settlement candidate in Settlement.All)
                {
                    if (candidate.IsCastle && !candidate.IsUnderSiege && candidate.OwnerClan?.Leader != null
                        && candidate.OwnerClan != Clan.PlayerClan)
                    {
                        castle = candidate;
                        break;
                    }
                }
                if (castle != null)
                {
                    previousOwner = castle.OwnerClan.Leader;
                    ChangeOwnerOfSettlementAction.ApplyByGift(castle, Hero.MainHero);
                    granted = true;
                }
            }

            bool owned = castle != null && castle.OwnerClan == Clan.PlayerClan;
            ctx.Check("setup.castle", owned, "player clan owns a castle",
                castle == null ? "no castle found" : (owned ? castle.StringId : "not owned after grant"));
            if (!owned)
            {
                yield break;
            }

            bool entered = false;
            bool? patrolBefore = null;
            try
            {
                // Vanilla entry: start the settlement encounter, the castle menus do the rest.
                entered = true;
                foreach (ScenarioStep step in ScenarioWaits.EnterCastle(castle))
                {
                    yield return step;
                }
                yield return ScenarioStep.Ticks(2);
                ctx.Check("setup.menu-castle", ScenarioWaits.CurrentMenuId() == "castle", "current menu is 'castle'",
                    ScenarioWaits.CurrentMenuId() ?? "null");

                bool here = Settlement.CurrentSettlement == castle;
                ctx.Check("setup.in-castle", here, "Settlement.CurrentSettlement is the castle",
                    Settlement.CurrentSettlement?.StringId ?? "null");
                if (!here)
                {
                    yield break;
                }

                GameMenuOption option = FindOption(campaign, "castle");
                ctx.Check("entry.option", option != null, "menu castle has option " + OptionId, option != null ? "ok" : "missing");
                if (option == null)
                {
                    yield break;
                }

                MenuCallbackArgs args = new MenuCallbackArgs((MapState)null, null);
                bool visible = option.OnCondition == null || option.OnCondition(args);
                ctx.Check("entry.condition", visible, "option shown for a player castle", visible.ToString());

                // The player entry point: what a click on the menu option runs.
                ctx.Check("time.before-open", !campaign.TimeControlModeLock, "no time lock before the panel opens", campaign.TimeControlModeLock.ToString());
                // A running mode, so that "restored" is distinguishable from the panel's Stop.
                // The panel must hand back whatever mode it found. A plain castle menu keeps time
                // stopped (vanilla reset StoppablePlay to Stop right after the close in the first rig
                // run), so the reference is the mode the game itself holds before the panel opens.
                CampaignTimeControlMode modeBefore = campaign.TimeControlMode;
                ctx.Log("time mode before opening: " + modeBefore);
                option.OnConsequence(args);

                GauntletLayer layer = null;
                for (int tick = 0; tick < WaitTicks && layer == null; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                    layer = FindLayer();
                    if (layer != null && layer.UIContext?.Root == null)
                    {
                        layer = null;
                    }
                }
                ctx.Check("panel.layer", layer != null, "own layer " + LayerName + " with a widget tree",
                    layer != null ? "ok" : "not up after " + WaitTicks + " ticks, open=" + DefensePanelLauncher.IsOpen);
                if (layer == null)
                {
                    yield break;
                }

                // Let the first layout pass bind the texts.
                yield return ScenarioStep.Ticks(3);

                Widget root = layer.UIContext.Root;
                DefensePanelVM vm = DefensePanelLauncher.ViewModel;
                ctx.Check("panel.viewmodel", vm != null, "launcher exposes the open view model", vm != null ? "ok" : "null");
                if (vm == null)
                {
                    yield break;
                }

                ctx.Check("panel.title", !string.IsNullOrEmpty(vm.Title) && vm.Title.Contains(castle.Name.ToString()) && root.FindChild("CwaiDefenseTitle", true) != null,
                    "title widget present, text names the fief", vm.Title);
                ctx.Check("panel.context", !string.IsNullOrEmpty(vm.Context) && root.FindChild("CwaiDefenseContext", true) != null,
                    "context line widget present with text", vm.Context);

                List<string> missing = new List<string>();
                foreach (string id in SectionIds)
                {
                    if (root.FindChild(id, true) == null)
                    {
                        missing.Add(id);
                    }
                }
                foreach (string id in new[] { "CwaiThreatRow", "CwaiOwnRow", "CwaiEnemyRow", "CwaiTargetRow", "CwaiDrillRow",
                    "CwaiAdvice", "CwaiReason", "CwaiPatrolStatus", "CwaiCloseButton", "CwaiCloseCorner" })
                {
                    if (root.FindChild(id, true) == null)
                    {
                        missing.Add(id);
                    }
                }
                ctx.Check("panel.sections", missing.Count == 0, "all six section headers and the rows are in the tree",
                    missing.Count == 0 ? "ok" : "missing: " + string.Join(", ", missing));

                bool emptyOrList = vm.HasEnemies ? vm.Enemies.Count > 0 : root.FindChild("CwaiNoEnemies", true) != null && !string.IsNullOrEmpty(vm.NoEnemiesText);
                ctx.Check("panel.enemies", emptyOrList, "known enemies listed, or the empty-state sentence present",
                    vm.HasEnemies ? vm.Enemies.Count + " rows" : "empty state: " + vm.NoEnemiesText);

                int expectedHints = FixedHints + vm.Enemies.Count;
                int hints = root.GetAllChildrenOfTypeRecursive<HintWidget>().Count;
                ctx.Check("panel.hints", hints == expectedHints,
                    FixedHints + " fixed hints + " + vm.Enemies.Count + " enemy rows = " + expectedHints, hints.ToString());

                ctx.Check("panel.time-locked", campaign.TimeControlModeLock && campaign.TimeControlMode == CampaignTimeControlMode.Stop,
                    "time stopped and locked while open", campaign.TimeControlMode + ", lock " + campaign.TimeControlModeLock);
                ctx.Check("panel.focus", ScreenManager.FocusedLayer == layer && ScreenManager.TopScreen != null,
                    "own layer holds the focus", ScreenManager.FocusedLayer?.GetType().Name ?? "null");

                ButtonWidget toggle = root.FindChild("CwaiPatrolToggle", true) as ButtonWidget;
                ctx.Check("panel.toggle", toggle != null, "patrol toggle is a button widget", toggle != null ? "ok" : "missing");
                ctx.Check("panel.patrol-status", !string.IsNullOrEmpty(vm.PatrolStatusText), "patrol status line has text", vm.PatrolStatusText);
                if (toggle == null)
                {
                    yield break;
                }

                // Click the toggle widget the way the input system does; the binding carries
                // IsSelected into the view model, which stores it through the behavior.
                bool before = DefensePanelBehavior.IsPlayerPatrolEnabled(castle);
                patrolBefore = before;
                // Throwaway first shot: the rig's first screenshot of a run still shows the loading screen.
                foreach (ScenarioStep step in ctx.Screenshot("warmup"))
                {
                    yield return step;
                }
                // Rig screenshots of the panel in both patrol states (evidence for the UI review, AK7).
                foreach (ScenarioStep step in ctx.Screenshot(before ? "defense-panel-patrols-on" : "defense-panel-patrols-off"))
                {
                    yield return step;
                }
                // Layout after the shot's render ticks: a hint overlay with a stretched height made each row as tall as the
                // scroll view, so only the first row was visible (rig job 20261215-103945-1e03). No hint may be that tall.
                Widget scroll = root.FindChild("CwaiSectionScroll", true);
                float tallestHint = 0f;
                foreach (HintWidget hint in root.GetAllChildrenOfTypeRecursive<HintWidget>())
                {
                    tallestHint = System.Math.Max(tallestHint, hint.Size.Y);
                }
                ctx.Check("layout.rows-compact", scroll != null && scroll.Size.Y > 0f && tallestHint < scroll.Size.Y / 4f,
                    "every hint overlay is shorter than a quarter of the section scroll view",
                    scroll == null ? "scroll view missing" : "tallest hint " + tallestHint + " px, scroll view " + scroll.Size.Y + " px");

                ClickWidget(toggle);
                yield return ScenarioStep.Ticks(2);
                bool stored = DefensePanelBehavior.IsPlayerPatrolEnabled(castle);
                ctx.Check("toggle.stored", stored == !before && vm.PatrolEnabled == !before && toggle.IsSelected == !before,
                    "click flips widget, view model and stored value to " + !before,
                    "stored=" + stored + ", vm=" + vm.PatrolEnabled + ", widget=" + toggle.IsSelected);
                if (stored != before)
                {
                    // Only once the state really flipped: a screenshot name may be used once per scenario.
                    foreach (ScenarioStep step in ctx.Screenshot(stored ? "defense-panel-patrols-on" : "defense-panel-patrols-off"))
                    {
                        yield return step;
                    }
                }

                // Close by clicking the footer button (Command.Click -> ExecuteClose).
                ClickWidget(root.FindChild("CwaiCloseButton", true) as ButtonWidget);
                yield return ScenarioStep.Ticks(2);
                ctx.Check("close.button", FindLayer() == null && !DefensePanelLauncher.IsOpen && DefensePanelLauncher.ViewModel == null,
                    "footer button closed layer and launcher", DefensePanelLauncher.IsOpen ? "still open" : "ok");
                CheckTimeRestored(ctx, campaign, modeBefore, "close.time-button");

                // Second round: reopen and close through the Esc path of the launcher.
                option.OnConsequence(args);
                GauntletLayer layer2 = null;
                for (int tick = 0; tick < WaitTicks && layer2 == null; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                    layer2 = FindLayer();
                }
                ctx.Check("esc.reopened", layer2 != null && DefensePanelLauncher.IsOpen, "panel opens again", layer2 != null ? "ok" : "not up");
                DefensePanelLauncher.CloseFromEscape();
                yield return ScenarioStep.Ticks(2);
                ctx.Check("close.esc", FindLayer() == null && !DefensePanelLauncher.IsOpen && DefensePanelLauncher.ViewModel == null,
                    "Esc path closed layer and launcher", DefensePanelLauncher.IsOpen ? "still open" : "ok");
                CheckTimeRestored(ctx, campaign, modeBefore, "close.time-esc");
            }
            finally
            {
                DefensePanelLauncher.Close();
                if (patrolBefore.HasValue)
                {
                    DefensePanelBehavior.SetPlayerPatrolEnabled(castle, patrolBefore.Value);
                }
                if (entered)
                {
                    TestRig.Harness.Fixtures.TownFixture.LeaveTownNow();
                }
                if (granted && previousOwner != null)
                {
                    ChangeOwnerOfSettlementAction.ApplyByGift(castle, previousOwner);
                }
            }
        }

        private static void CheckTimeRestored(IScenarioContext ctx, Campaign campaign, CampaignTimeControlMode modeBefore, string id)
        {
            ctx.Check(id, !campaign.TimeControlModeLock && campaign.TimeControlMode == modeBefore,
                "time lock released and mode back to " + modeBefore, campaign.TimeControlMode + ", lock " + campaign.TimeControlModeLock);
        }

        // ButtonWidget.HandleClick is what OnMouseReleased runs for a real click (toggle flip, click
        // handlers, Command.Click); it is protected, so reach it by reflection.
        private static void ClickWidget(ButtonWidget button)
        {
            typeof(ButtonWidget).GetMethod("HandleClick", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(button, null);
        }

        private static GameMenuOption FindOption(Campaign campaign, string menuId)
        {
            GameMenu menu = campaign.GameMenuManager.GetGameMenu(menuId);
            if (menu == null)
            {
                return null;
            }
            foreach (GameMenuOption option in menu.MenuOptions)
            {
                if (option.IdString == OptionId)
                {
                    return option;
                }
            }
            return null;
        }

        private static GauntletLayer FindLayer()
        {
            ScreenBase screen = ScreenManager.TopScreen;
            if (screen == null)
            {
                return null;
            }
            for (int i = 0; i < screen.Layers.Count; i++)
            {
                GauntletLayer layer = screen.Layers[i] as GauntletLayer;
                if (layer != null && layer.Name == LayerName)
                {
                    return layer;
                }
            }
            return null;
        }
    }
}
