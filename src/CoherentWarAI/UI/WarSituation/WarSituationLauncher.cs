using System;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using SandBox.View.Map;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;
using TaleWorlds.TwoDimension;
using TaleWorlds.Core;

namespace CoherentWarAI.UI.WarSituation
{
    /// <summary>
    /// Single entry point of the war situation window (slice 2). Opens it as an own Gauntlet
    /// layer on top of the map screen and tears it down the way <c>DefensePanelLauncher</c> does:
    /// remove layer, drop focus, release the movie, finalize the view model, unload the sprite
    /// category we loaded, restore the time mode. Read-only: nothing here changes the game.
    /// </summary>
    public static class WarSituationLauncher
    {
        public const string LayerName = "CoherentWarAI_WarSituation";
        public const string MovieName = "CoherentWarAI_WarSituation";

        // Above the map's own layers, same band as the defense panel.
        private const int LayerOrder = 4000;

        // Vanilla's clan screen loads this category for the progress bar the threat row uses.
        private const string SpriteCategoryName = "ui_clan";

        private static GauntletLayer _layer;
        private static GauntletMovieIdentifier _movie;
        private static WarSituationVM _viewModel;
        private static ScreenBase _screen;
        private static SpriteCategory _category;
        private static bool _loadedCategory;
        private static bool _lockedTime;
        private static CampaignTimeControlMode _previousTimeMode;
        private static int _changedInFrame = -1;
        private const string DefaultOpenWay = "direct call";
        private const string DefaultCloseWay = "other: game end, screen change or error";
        private static string _openWay = DefaultOpenWay;
        private static string _closeWay = DefaultCloseWay;
        private static string _parsedKeyName;
        private static InputKey _parsedKey = InputKey.Invalid;

        public static bool IsOpen => _layer != null;

        /// <summary>In-game test: the key poller view is attached to the campaign map screen.</summary>
        public static bool IsKeyAttached => MapScreen.Instance?.GetMapView<WarSituationMapView>() != null;

        /// <summary>The open window's data source, null when closed (read by the rig scenario).</summary>
        public static WarSituationVM ViewModel => _viewModel;

        /// <summary>
        /// The configured key, or <see cref="InputKey.Invalid"/> when the page says unbound,
        /// the name is unknown or the window is switched off.
        /// </summary>
        public static InputKey ConfiguredKey()
        {
            CoherentWarAISettings settings = CoherentWarAISettings.Current;
            if (settings == null || !settings.EnableWarSituationWindow)
            {
                return InputKey.Invalid;
            }
            // Parsed once per setting value, not per frame; a changed MCM choice is picked up here.
            string name = settings.WarSituationKey;
            if (!string.Equals(name, _parsedKeyName, StringComparison.Ordinal))
            {
                _parsedKeyName = name;
                _parsedKey = !string.IsNullOrEmpty(name) && name != WarSituationKeys.None
                    && Enum.TryParse(name, out InputKey parsed) ? parsed : InputKey.Invalid;
            }
            return _parsedKey;
        }

        /// <summary>
        /// What the window key does: open when closed, close when open. Does nothing in the
        /// frame the window was just opened or closed (the map view and Tick both see the key).
        /// </summary>
        public static void Toggle()
        {
            if (_changedInFrame == Utilities.EngineFrameNo)
            {
                return;
            }
            if (_layer != null)
            {
                _closeWay = "key";
                Close();
            }
            else
            {
                _openWay = "key";
                Open();
            }
        }

        /// <summary>
        /// Opens the window over the map. Silent without a realm or with the feature off (AK5: the
        /// UI stays mute without a kingdom), when already open or when the map is not the top
        /// screen. A realm whose snapshot cannot be read gets a message instead of nothing.
        /// </summary>
        public static void Open()
        {
            if (_layer != null)
            {
                return;
            }
            try
            {
                ScreenBase screen = ScreenManager.TopScreen;
                CoherentWarAISettings settings = CoherentWarAISettings.Current;
                string refused = !(screen is MapScreen) ? "the map is not the top screen"
                    : settings == null || !settings.EnableWarSituationWindow ? "the window is switched off in the settings"
                    : WarSituationSnapshotBuilder.PlayerRealm() == null ? "the player leads no realm"
                    : null;
                if (refused != null)
                {
                    LogNotOpened(refused);
                    return;
                }

                // One read of the engine state, handed on to the view model.
                WarSituationSnapshot snapshot = WarSituationSnapshotBuilder.Build();
                if (snapshot == null)
                {
                    LogNotOpened("the war situation could not be read");
                    InformationManager.DisplayMessage(new InformationMessage(
                        new TextObject("{=CWAI_WsUnavailable}The war situation is not available right now.").ToString()));
                    return;
                }

                SpriteCategory category = UIResourceManager.GetSpriteCategory(SpriteCategoryName);
                _loadedCategory = category != null && !category.IsLoaded;
                _category = UIResourceManager.LoadSpriteCategory(SpriteCategoryName);

                _viewModel = new WarSituationVM(snapshot, CloseFromButton);
                _layer = new GauntletLayer(LayerName, LayerOrder, true);
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                _layer.IsFocusLayer = true;
                ScreenManager.TrySetFocus(_layer);
                screen.AddLayer(_layer);
                _screen = screen;
                _movie = _layer.LoadMovie(MovieName, _viewModel);
                _changedInFrame = Utilities.EngineFrameNo;
                WarAiLog.Ui("war situation window", "opened (" + _openWay + ")");
                WarAiLog.Count(DayFeatures.WarSituation, DayFeatures.Opened);

                // Time stays stopped while the window is open; restored on close.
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
                WarAiLog.ErrorOnce("WarSituation.Open", exception);
                Close();
            }
        }

        /// <summary>A key press that opened nothing is still a line in the detailed log, with the reason.</summary>
        private static void LogNotOpened(string reason)
        {
            if (_openWay == "key")
            {
                WarAiLog.Ui("war situation window", "key pressed, nothing opened: " + reason);
            }
            _openWay = DefaultOpenWay;
        }

        /// <summary>Per-frame hook (SubModule tick): Esc or the window key closes the window.</summary>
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
                if (ScreenManager.TopScreen != _screen || ScreenManager.FocusedLayer != _layer)
                {
                    return;
                }
                // The player left the realm while the window was open: nothing to show any more (AK5).
                if (WarSituationSnapshotBuilder.PlayerRealm() == null)
                {
                    _closeWay = "player left the realm";
                    Close();
                    return;
                }
                if (_layer.Input.IsHotKeyReleased("Exit"))
                {
                    CloseFromEscape();
                    return;
                }
                InputKey key = ConfiguredKey();
                if (key != InputKey.Invalid && _layer.Input.IsKeyPressed(key))
                {
                    Toggle();
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("WarSituation.Tick", exception);
                Close();
            }
        }

        /// <summary>
        /// What Esc does once Tick has seen the key: close the window and wipe the key state of
        /// this frame so the map's escape menu does not open too. Public so the rig scenario
        /// can drive the Esc path without a synthetic key event.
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
                WarAiLog.ErrorOnce("WarSituation.ClearKeys", exception);
            }
        }

        /// <summary>What the window's Close button does; separate from <see cref="Close"/> so the log can tell the ways apart.</summary>
        public static void CloseFromButton()
        {
            _closeWay = "button";
            Close();
        }

        /// <summary>Every teardown step runs in its own try so one failure cannot leave the time lock behind.</summary>
        public static void Close()
        {
            bool wasOpen = _layer != null;
            // Time first: a stuck lock freezes the whole campaign.
            Guarded("WarSituation.Close.Time", () =>
            {
                Campaign campaign = Campaign.Current;
                if (_lockedTime && campaign != null)
                {
                    campaign.SetTimeControlModeLock(false);
                    campaign.TimeControlMode = _previousTimeMode;
                }
            });
            Guarded("WarSituation.Close.Layer", () =>
            {
                if (_layer != null && _screen != null)
                {
                    _screen.RemoveLayer(_layer);
                }
            });
            Guarded("WarSituation.Close.Focus", () =>
            {
                if (_layer != null)
                {
                    _layer.IsFocusLayer = false;
                    ScreenManager.TryLoseFocus(_layer);
                }
            });
            Guarded("WarSituation.Close.Movie", () =>
            {
                if (_layer != null && _movie != null)
                {
                    _layer.ReleaseMovie(_movie);
                }
            });
            Guarded("WarSituation.Close.ViewModel", () => _viewModel?.OnFinalize());
            Guarded("WarSituation.Close.Category", () =>
            {
                if (_loadedCategory && _category != null)
                {
                    _category.Unload();
                }
            });
            // A hovered hint would otherwise stay on screen with no widget left to end it.
            Guarded("WarSituation.Close.Tooltip", () => MBInformationManager.HideInformations());

            if (wasOpen)
            {
                Guarded("WarSituation.Close.Frame", () => _changedInFrame = Utilities.EngineFrameNo);
            }
            _layer = null;
            _movie = null;
            _viewModel = null;
            _screen = null;
            _category = null;
            _loadedCategory = false;
            _lockedTime = false;

            if (wasOpen)
            {
                WarAiLog.Ui("war situation window", "closed (" + _closeWay + ")");
                WarAiLog.Count(DayFeatures.WarSituation, DayFeatures.Closed);
            }
            _openWay = DefaultOpenWay;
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
