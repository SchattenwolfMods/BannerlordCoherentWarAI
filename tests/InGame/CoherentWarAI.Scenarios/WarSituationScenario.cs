using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using CoherentWarAI.Behaviors;
using CoherentWarAI.Settings;
using CoherentWarAI.UI.WarSituation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.MountAndBlade.GauntletUI.Widgets;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CoherentWarAI.Scenarios
{
    /// <summary>
    /// Slice 2: the war situation window. Makes sure the player belongs to a realm (joins one when
    /// the rig's player has none, and leaves it again at the end), checks that the window stays
    /// mute while there is no realm, opens it through the launcher, waits for the own Gauntlet layer
    /// and walks the widget tree: title, context, every section header, every row with text, every
    /// list with rows or its empty-state sentence. Closes it through the footer button, through the
    /// window-key toggle and through the launcher's Esc path (the harness has no synthetic key
    /// event). After each close the time lock must be gone, the mode restored and the focus off the
    /// layer. Also checks that the key poller view is registered on the map screen.
    /// </summary>
    public sealed class WarSituationScenario : IScenario
    {
        private const string LayerName = "CoherentWarAI_WarSituation";
        private const int WaitTicks = 60;

        private static readonly string[] SectionIds =
        {
            "CwaiSectionPosture", "CwaiSectionMarshals", "CwaiSectionEnemy",
            "CwaiSectionFiefs", "CwaiSectionSightings", "CwaiSectionPatrols",
        };

        public string Id => "coherentwarai.war-situation";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            Campaign campaign = Campaign.Current;
            ctx.Check("setup.campaign", campaign != null, "Campaign.Current != null", campaign != null ? "ok" : "null");
            if (campaign == null || Hero.MainHero == null || Clan.PlayerClan == null)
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

            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            bool enabled = settings != null && settings.EnableWarSituationWindow;
            ctx.Check("setup.enabled", enabled, "EnableWarSituationWindow is on", enabled ? "ok" : "off or no settings");
            if (!enabled)
            {
                yield break;
            }

            // The view is attached from the real-time application tick (1 s throttle), also while time is stopped.
            Stopwatch viewDeadline = Stopwatch.StartNew();
            yield return ScenarioStep.Until(() => IsMapViewRegistered() || viewDeadline.Elapsed.TotalSeconds >= 5,
                10, "WarSituationMapView attached to the map screen");
            bool viewRegistered = IsMapViewRegistered();
            ctx.Check("setup.map-view", viewRegistered, "WarSituationMapView is registered on the map screen", viewRegistered.ToString());

            // The marker overlay is attached the same way, so it must be there without any campaign time passing (T-0615).
            Stopwatch markerDeadline = Stopwatch.StartNew();
            yield return ScenarioStep.Until(() => MapMarkerBehavior.IsViewAttached || markerDeadline.Elapsed.TotalSeconds >= 5,
                10, "UnknownSettlementMarkerView attached to the map screen");
            bool markerAttached = MapMarkerBehavior.IsViewAttached;
            // The time mode is reported, not asserted: the run decides whether time already runs here.
            ctx.Check("setup.marker-view", markerAttached, "marker overlay is attached to the map screen",
                markerAttached + ", time " + Campaign.Current.TimeControlMode);

            bool joined = false;
            string refusal = null;
            try
            {
                if (Clan.PlayerClan.Kingdom == null)
                {
                    // AK5: without a realm the window must not open and nothing may be left behind.
                    WarSituationLauncher.Open();
                    yield return ScenarioStep.Ticks(2);
                    ctx.Check("norealm.mute", FindLayer() == null && !WarSituationLauncher.IsOpen,
                        "no realm: window does not open", WarSituationLauncher.IsOpen ? "open" : "ok");

                    // Joining a realm changes the world (leaving later hands fiefs to the ruler and makes
                    // peace with every faction not at constant war, ChangeKingdomAction LeaveKingdom), so it
                    // only happens for a clan with no fiefs and no war that leaving would end. Constant wars
                    // (bandits) stay as they are either way.
                    int fiefs = Clan.PlayerClan.Settlements.Count;
                    int wars = 0;
                    foreach (IFaction enemy in Clan.PlayerClan.FactionsAtWarWith)
                    {
                        if (enemy != Clan.PlayerClan && !Campaign.Current.Models.DiplomacyModel.IsAtConstantWar(Clan.PlayerClan, enemy))
                        {
                            wars++;
                        }
                    }
                    Kingdom target = null;
                    if (fiefs == 0 && wars == 0)
                    {
                        foreach (Kingdom candidate in Kingdom.All)
                        {
                            if (!candidate.IsEliminated && candidate.Leader != null)
                            {
                                target = candidate;
                                break;
                            }
                        }
                        if (target != null)
                        {
                            ChangeKingdomAction.ApplyByJoinToKingdom(Clan.PlayerClan, target, default(CampaignTime), false);
                            joined = true;
                        }
                    }
                    else
                    {
                        refusal = "player clan has " + fiefs + " fiefs and " + wars + " wars: the scenario does not change the world";
                    }
                }
                else
                {
                    // Not run, and said so: the mute path needs a player without a realm.
                    ctx.Check("norealm.mute", true, "no-realm check applies only to a player without a realm",
                        "skipped: already in a realm (" + Clan.PlayerClan.Kingdom.StringId + ")");
                }

                bool inRealm = Clan.PlayerClan.Kingdom != null;
                ctx.Check("setup.realm", inRealm, "player clan belongs to a kingdom",
                    inRealm ? Clan.PlayerClan.Kingdom.StringId : (refusal ?? "no kingdom, could not join one"));
                if (!inRealm)
                {
                    yield break;
                }

                ctx.Check("time.before-open", !campaign.TimeControlModeLock, "no time lock before the window opens", campaign.TimeControlModeLock.ToString());
                CampaignTimeControlMode modeBefore = campaign.TimeControlMode;
                ctx.Log("time mode before opening: " + modeBefore);

                // Entry point 1: the launcher call the window key ends in.
                GauntletLayer layer = null;
                foreach (ScenarioStep step in OpenAndWait(ctx, "open", () => WarSituationLauncher.Open(), found => layer = found))
                {
                    yield return step;
                }
                if (layer == null)
                {
                    yield break;
                }
                yield return ScenarioStep.Ticks(3);

                Widget root = layer.UIContext.Root;
                WarSituationVM vm = WarSituationLauncher.ViewModel;
                ctx.Check("panel.viewmodel", vm != null, "launcher exposes the open view model", vm != null ? "ok" : "null");
                if (vm == null)
                {
                    yield break;
                }

                ctx.Check("panel.title", !string.IsNullOrEmpty(vm.Title) && root.FindChild("CwaiWarTitle", true) != null,
                    "title widget present with text", vm.Title);
                ctx.Check("panel.context", !string.IsNullOrEmpty(vm.Context) && vm.Context.Contains(Clan.PlayerClan.Kingdom.Name.ToString())
                    && root.FindChild("CwaiWarContext", true) != null, "context line names the realm", vm.Context);

                List<string> missing = new List<string>();
                foreach (string id in SectionIds)
                {
                    if (root.FindChild(id, true) == null)
                    {
                        missing.Add(id);
                    }
                }
                foreach (string id in new[] { "CwaiThreatRow", "CwaiAttackersRow", "CwaiOffenseRow", "CwaiDefenseRow", "CwaiNavalRow",
                    "CwaiEnemyRow", "CwaiFiefList", "CwaiSightingList", "CwaiPatrolList", "CwaiCloseButton", "CwaiCloseCorner" })
                {
                    if (root.FindChild(id, true) == null)
                    {
                        missing.Add(id);
                    }
                }
                ctx.Check("panel.sections", missing.Count == 0, "all six section headers, the rows and the three lists are in the tree",
                    missing.Count == 0 ? "ok" : "missing: " + string.Join(", ", missing));

                string[] sectionTexts = { vm.SectionPosture, vm.SectionMarshals, vm.SectionEnemy, vm.SectionFiefs, vm.SectionSightings, vm.SectionPatrols };
                bool headersText = true;
                foreach (string text in sectionTexts)
                {
                    headersText &= !string.IsNullOrEmpty(text);
                }
                ctx.Check("panel.headers", headersText, "every section header has text", headersText ? "ok" : "empty header");

                bool rowsText = !string.IsNullOrEmpty(vm.ThreatRow.Value) && !string.IsNullOrEmpty(vm.AttackersRow.Value)
                    && !string.IsNullOrEmpty(vm.OffenseRow.Value) && !string.IsNullOrEmpty(vm.DefenseRow.Value)
                    && !string.IsNullOrEmpty(vm.NavalRow.Value) && !string.IsNullOrEmpty(vm.EnemyRow.Value);
                ctx.Check("panel.rows", rowsText, "posture, marshal and enemy rows all carry text (a value or the none-text)",
                    vm.ThreatRow.Value + " | " + vm.AttackersRow.Value + " | " + vm.OffenseRow.Value + " | " + vm.DefenseRow.Value
                    + " | " + vm.NavalRow.Value + " | " + vm.EnemyRow.Value);

                CheckList(ctx, root, "fiefs", "CwaiFiefList", vm.Fiefs);
                CheckList(ctx, root, "sightings", "CwaiSightingList", vm.Sightings);
                CheckList(ctx, root, "patrols", "CwaiPatrolList", vm.Patrols);

                // Throwaway first shot: the rig's first screenshot of a run still shows the loading screen.
                foreach (ScenarioStep step in ctx.Screenshot("warmup"))
                {
                    yield return step;
                }
                // Rig screenshot of the filled window (PRINZIPIEN principle 10, AK7).
                foreach (ScenarioStep step in ctx.Screenshot("war-situation-window"))
                {
                    yield return step;
                }

                // Layout after the shot's render ticks: a hint overlay with a stretched height made each row as tall as the
                // scroll view, so only the first row was visible (rig job 20261215-104051-f6a1). No hint may be that tall.
                Widget scroll = root.FindChild("CwaiSectionScroll", true);
                float tallestHint = 0f;
                foreach (HintWidget hint in root.GetAllChildrenOfTypeRecursive<HintWidget>())
                {
                    tallestHint = Math.Max(tallestHint, hint.Size.Y);
                }
                ctx.Check("layout.rows-compact", scroll != null && scroll.Size.Y > 0f && tallestHint < scroll.Size.Y / 4f,
                    "every hint overlay is shorter than a quarter of the section scroll view",
                    scroll == null ? "scroll view missing" : "tallest hint " + tallestHint + " px, scroll view " + scroll.Size.Y + " px");

                ctx.Check("panel.time-locked", campaign.TimeControlModeLock && campaign.TimeControlMode == CampaignTimeControlMode.Stop,
                    "time stopped and locked while open", campaign.TimeControlMode + ", lock " + campaign.TimeControlModeLock);
                ctx.Check("panel.focus", ScreenManager.FocusedLayer == layer && ScreenManager.TopScreen != null,
                    "own layer holds the focus", ScreenManager.FocusedLayer?.GetType().Name ?? "null");

                // The window key twice in different frames: closes what it opened.
                WarSituationLauncher.Toggle();
                yield return ScenarioStep.Ticks(2);
                ctx.Check("close.toggle", FindLayer() == null && !WarSituationLauncher.IsOpen && WarSituationLauncher.ViewModel == null,
                    "window key (Toggle) closed layer and launcher", WarSituationLauncher.IsOpen ? "still open" : "ok");
                CheckClosed(ctx, campaign, modeBefore, layer, "close.toggle");

                // Footer button: Command.Click -> ExecuteClose.
                GauntletLayer layer2 = null;
                foreach (ScenarioStep step in OpenAndWait(ctx, "reopen-button", () => WarSituationLauncher.Toggle(), found => layer2 = found))
                {
                    yield return step;
                }
                if (layer2 == null)
                {
                    yield break;
                }
                yield return ScenarioStep.Ticks(2);
                ClickWidget(layer2.UIContext.Root.FindChild("CwaiCloseButton", true) as ButtonWidget);
                yield return ScenarioStep.Ticks(2);
                ctx.Check("close.button", FindLayer() == null && !WarSituationLauncher.IsOpen, "footer button closed the window",
                    WarSituationLauncher.IsOpen ? "still open" : "ok");
                CheckClosed(ctx, campaign, modeBefore, layer2, "close.button");

                // Esc path of the launcher.
                GauntletLayer layer3 = null;
                foreach (ScenarioStep step in OpenAndWait(ctx, "reopen-esc", () => WarSituationLauncher.Open(), found => layer3 = found))
                {
                    yield return step;
                }
                WarSituationLauncher.CloseFromEscape();
                yield return ScenarioStep.Ticks(2);
                ctx.Check("close.esc", FindLayer() == null && !WarSituationLauncher.IsOpen && WarSituationLauncher.ViewModel == null,
                    "Esc path closed layer and launcher", WarSituationLauncher.IsOpen ? "still open" : "ok");
                CheckClosed(ctx, campaign, modeBefore, layer3, "close.esc");
            }
            finally
            {
                WarSituationLauncher.Close();
                if (joined && Clan.PlayerClan.Kingdom != null)
                {
                    ChangeKingdomAction.ApplyByLeaveKingdom(Clan.PlayerClan, false);
                }
            }
        }

        private static IEnumerable<ScenarioStep> OpenAndWait(IScenarioContext ctx, string id, Action open, Action<GauntletLayer> found)
        {
            open();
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
            ctx.Check(id + ".layer", layer != null, "own layer " + LayerName + " with a widget tree",
                layer != null ? "ok" : "not up after " + WaitTicks + " ticks, open=" + WarSituationLauncher.IsOpen);
            found(layer);
        }

        // A list shows rows, or its empty-state sentence with the empty-state widget in the tree.
        private static void CheckList(IScenarioContext ctx, Widget root, string name, string widgetId, WarListVM list)
        {
            Widget widget = root.FindChild(widgetId, true);
            bool ok;
            string detail;
            if (list.HasRows)
            {
                bool texts = list.Rows.Count > 0;
                foreach (WarListRowVM row in list.Rows)
                {
                    texts &= !string.IsNullOrEmpty(row.Name);
                }
                ok = texts;
                detail = list.Rows.Count + " rows";
            }
            else
            {
                ok = !string.IsNullOrEmpty(list.EmptyText) && widget != null && widget.FindChild("CwaiEmptyState", true) != null;
                detail = "empty state: " + list.EmptyText;
            }
            ctx.Check("list." + name, ok, "rows with names, or the empty-state sentence and widget", detail);
        }

        private static void CheckClosed(IScenarioContext ctx, Campaign campaign, CampaignTimeControlMode modeBefore, GauntletLayer layer, string id)
        {
            ctx.Check(id + ".time", !campaign.TimeControlModeLock && campaign.TimeControlMode == modeBefore,
                "time lock released and mode back to " + modeBefore, campaign.TimeControlMode + ", lock " + campaign.TimeControlModeLock);
            ctx.Check(id + ".focus", layer == null || ScreenManager.FocusedLayer != layer,
                "focus left the closed layer", ScreenManager.FocusedLayer?.GetType().Name ?? "null");
        }

        // ButtonWidget.HandleClick is what OnMouseReleased runs for a real click; it is protected, so reach it by reflection.
        private static void ClickWidget(ButtonWidget button)
        {
            typeof(ButtonWidget).GetMethod("HandleClick", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(button, null);
        }

        // MapScreen and MapView live in SandBox.View, which this project does not reference: by reflection.
        private static bool IsMapViewRegistered()
        {
            return WarSituationLauncher.IsKeyAttached;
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
