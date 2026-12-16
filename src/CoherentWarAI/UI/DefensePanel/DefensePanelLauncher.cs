using System;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;
using TaleWorlds.TwoDimension;

namespace CoherentWarAI.UI.DefensePanel
{
    /// <summary>
    /// Single entry point the "Defense" menu option calls. Opens the panel as an own modal
    /// Gauntlet layer on top of the map screen (the town or castle menu stays underneath) and
    /// tears it down the way vanilla's clan screen does: remove layer, drop focus, release the
    /// movie, finalize the view model, unload the sprite category we loaded.
    /// </summary>
    public static class DefensePanelLauncher
    {
        public const string LayerName = "CoherentWarAI_DefensePanel";
        public const string MovieName = "CoherentWarAI_DefensePanel";

        // Above the map's own layers, same band the in-house popups use.
        private const int LayerOrder = 4000;

        // Vanilla's clan screen loads this category for the progress bars our prefab uses.
        private const string SpriteCategoryName = "ui_clan";

        private static GauntletLayer _layer;
        private static GauntletMovieIdentifier _movie;
        private static DefensePanelVM _viewModel;
        private static ScreenBase _screen;
        private static SpriteCategory _category;
        private static bool _loadedCategory;
        private static bool _lockedTime;
        private static CampaignTimeControlMode _previousTimeMode;
        private const string DefaultCloseWay = "other: game end, screen change or error";
        private static string _closeWay = DefaultCloseWay;

        public static bool IsOpen => _layer != null;

        /// <summary>The open panel's data source, null when closed (read by the rig scenario).</summary>
        public static DefensePanelVM ViewModel => _viewModel;

        public static void Open(Settlement settlement)
        {
            if (_layer != null)
            {
                return;
            }
            try
            {
                ScreenBase screen = ScreenManager.TopScreen;
                if (screen == null || settlement == null)
                {
                    return;
                }

                // One read of the engine state, handed on to the view model.
                DefensePanelSnapshot snapshot = DefensePanelSnapshotBuilder.Build(settlement);
                if (snapshot == null)
                {
                    InformationManager.DisplayMessage(new InformationMessage(
                        new TextObject("{=CWAI_DefReportUnavailable}The defense report is not available right now.").ToString()));
                    return;
                }

                SpriteCategory category = UIResourceManager.GetSpriteCategory(SpriteCategoryName);
                _loadedCategory = category != null && !category.IsLoaded;
                _category = UIResourceManager.LoadSpriteCategory(SpriteCategoryName);

                _viewModel = new DefensePanelVM(settlement, snapshot, CloseFromButton);
                _layer = new GauntletLayer(LayerName, LayerOrder, true);
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                _layer.IsFocusLayer = true;
                ScreenManager.TrySetFocus(_layer);
                screen.AddLayer(_layer);
                _screen = screen;
                _movie = _layer.LoadMovie(MovieName, _viewModel);
                WarAiLog.Ui("defense panel", "opened at " + settlement.Name + " (menu option)");
                WarAiLog.Count(DayFeatures.DefensePanel, DayFeatures.Opened);

                // Time stays stopped while the panel is open; restored on close.
                Campaign campaign = Campaign.Current;
                if (campaign != null && !campaign.TimeControlModeLock)
                {
                    _previousTimeMode = campaign.TimeControlMode;
                    campaign.TimeControlMode = CampaignTimeControlMode.Stop;
                    campaign.SetTimeControlModeLock(true);
                    _lockedTime = true;
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DefensePanel.Open", exception);
                Close();
            }
        }

        /// <summary>Per-frame hook (SubModule tick): Esc closes the panel.</summary>
        public static void Tick()
        {
            if (_layer == null)
            {
                return;
            }
            try
            {
                // Only while our screen is on top and our layer holds the focus: another layer
                // (or a different screen) owns Esc otherwise.
                if (ScreenManager.TopScreen == _screen
                    && ScreenManager.FocusedLayer == _layer
                    && _layer.Input.IsHotKeyReleased("Exit"))
                {
                    CloseFromEscape();
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DefensePanel.Tick", exception);
                Close();
            }
        }

        /// <summary>
        /// What Esc does once Tick has seen the key: close the panel and wipe the key state of
        /// this frame so the map's escape menu (polled on its scene layer) does not open too.
        /// Public so the rig scenario can drive the Esc path without a synthetic key event.
        /// </summary>
        public static void CloseFromEscape()
        {
            _closeWay = "Esc";
            Close();
            try
            {
                Input.ClearKeys();
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("DefensePanel.ClearKeys", exception);
            }
        }

        /// <summary>What the panel's Close button does; separate from <see cref="Close"/> so the log can tell the ways apart.</summary>
        public static void CloseFromButton()
        {
            _closeWay = "button";
            Close();
        }

        /// <summary>
        /// Every teardown step runs in its own try so one failure cannot leave the time lock,
        /// the sprite category or the view model behind.
        /// </summary>
        public static void Close()
        {
            bool wasOpen = _layer != null;
            // Time first: a stuck lock freezes the whole campaign.
            Guarded("DefensePanel.Close.Time", () =>
            {
                Campaign campaign = Campaign.Current;
                if (_lockedTime && campaign != null)
                {
                    campaign.SetTimeControlModeLock(false);
                    campaign.TimeControlMode = _previousTimeMode;
                }
            });
            Guarded("DefensePanel.Close.Layer", () =>
            {
                if (_layer != null && _screen != null)
                {
                    _screen.RemoveLayer(_layer);
                }
            });
            Guarded("DefensePanel.Close.Focus", () =>
            {
                if (_layer != null)
                {
                    _layer.IsFocusLayer = false;
                    ScreenManager.TryLoseFocus(_layer);
                }
            });
            Guarded("DefensePanel.Close.Movie", () =>
            {
                if (_layer != null && _movie != null)
                {
                    _layer.ReleaseMovie(_movie);
                }
            });
            Guarded("DefensePanel.Close.ViewModel", () => _viewModel?.OnFinalize());
            Guarded("DefensePanel.Close.Category", () =>
            {
                if (_loadedCategory && _category != null)
                {
                    _category.Unload();
                }
            });
            // A hovered hint would otherwise stay on screen with no widget left to end it.
            Guarded("DefensePanel.Close.Tooltip", () => MBInformationManager.HideInformations());

            _layer = null;
            _movie = null;
            _viewModel = null;
            _screen = null;
            _category = null;
            _loadedCategory = false;
            _lockedTime = false;

            if (wasOpen)
            {
                WarAiLog.Ui("defense panel", "closed (" + _closeWay + ")");
                WarAiLog.Count(DayFeatures.DefensePanel, DayFeatures.Closed);
            }
            _closeWay = DefaultCloseWay;
        }

        private static void Guarded(string key, Action step)
        {
            try
            {
                step();
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce(key, exception);
            }
        }
    }
}
