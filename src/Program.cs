using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatNotifier
{
    /// <summary>
    /// Entry point.
    ///
    /// Tray-resident by design (build.md §1): the app runs a hidden tray host as its main window,
    /// and the settings window is created detached and hidden. The process, the tray icon and the
    /// notifications all survive the window being hidden. The window is hidden with Win32
    /// (§11.3) and the Notifier lives on its own thread (§11.4), so nothing goes silent.
    /// </summary>
    public static class Program
    {
        private static Mutex _singleInstance;
        private static AppCore _core;
        private static MainWindow _window;
        private static TrayHost _tray;

        [STAThread]
        public static int Main(string[] args)
        {
            // Never write to stderr from a GUI app (§11.3). Log to a file instead.
            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PoeChatNotifier");
            string logPath = Path.Combine(logDir, "poe-chat-notifier.log");
            Log.Init(logPath);

            try
            {
                return Run(args);
            }
            catch (Exception ex)
            {
                Log.Error("fatal", ex);
                try
                {
                    MessageBox.Show("PoE Chat Notifier hit an unexpected error:\n\n" + ex.Message +
                                    "\n\nDetails were written to:\n" + logPath,
                                    "PoE Chat Notifier", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
                return 1;
            }
        }

        private static int Run(string[] args)
        {
            bool created;
            _singleInstance = new Mutex(true, "Local\\PoeChatNotifier.SingleInstance", out created);
            if (!created)
            {
                MessageBox.Show("PoE Chat Notifier is already running.\nLook for its icon in the system tray.",
                                "PoE Chat Notifier", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppConfig config = AppConfig.Load(GamePaths.ConfigFilePath());

            // First run: create the seed rule and pre-fill whatever game log we can find.
            bool firstRun = !File.Exists(config.ConfigPath);
            if (config.Rules.Count == 0) config.Rules.Add(Rule.Seed());
            if (firstRun)
            {
                string p1 = GamePaths.Detect("poe1");
                string p2 = GamePaths.Detect("poe2");
                if (p1 != null) config.LogPathPoe1 = p1;
                if (p2 != null) config.LogPathPoe2 = p2;
                // With nothing to watch, start idle so the first run does not pop an error.
                config.StartWatchingOnLaunch = config.ActiveLogPath().Length > 0;
                config.Save();
            }

            Log.Info("starting; config=" + config.ConfigPath + " log=" + config.ActiveLogPath());

            _core = new AppCore(config);

            // The tray host is the application's main window: 1x1, invisible, never in the taskbar.
            _tray = new TrayHost();
            _window = new MainWindow(_core);

            _tray.ShowSettingsRequested += delegate { ShowSettings(); };
            _tray.ToggleWatchingRequested += delegate { ToggleWatching(); };
            _tray.MuteForRequested += delegate(MuteOptions.Option option) { MuteFor(option); };
            _tray.UnmuteRequested += delegate { Unmute(); };
            _window.MuteChanged += delegate { UpdateTrayState(); };
            _window.ThemeChanged += delegate { RebuildWindowForTheme(); };
            _tray.TestRequested += delegate { _core.PlayPreview("", config.MasterVolume); };

            bool headless = Array.IndexOf(args ?? new string[0], "--hidden") >= 0;

            // Intentionally NO Shown handler on the tray host.
            //
            // A Shown handler means WinForms' Application.Run(form) calls form.Show() on it, which
            // makes the host a *visible top-level window*. Explorer then lists it in alt-tab/win-tab
            // even though it is cloaked and parked off-screen, which is exactly the ghost window
            // users saw. The host must never be shown: Application.Run(form) creates the handle and
            // pumps messages for both a shown and an unshown form.
            _tray.HandleCreated += delegate
            {
                // Run the post-startup work on the message loop, not inside a Shown event.
                _tray.BeginInvoke((MethodInvoker)delegate
                {
                    if (config.StartWatchingOnLaunch) StartWatchingQuietly();
                    UpdateTrayState();

                    if (!headless) ShowSettings();
                    else Log.Info("started hidden");
                });
            };

            // Prevent anything from ever making the host visible (defensive: a stray Show() call,
            // a restore from the taskbar, or a future refactor must not resurrect the ghost).
            _tray.VisibleChanged += delegate
            {
                if (_tray.Visible) _tray.HideAsTrayHost();
            };

            Application.Run(_tray);

            // Application.Exit() returns here. Save once more on the way out so the state the user
            // last saw (in particular which game is being logged) is definitely on disk, even if an
            // earlier write was skipped or failed.
            try
            {
                string saveError = _core.Config.Save();
                if (saveError != null)
                    Log.Error("could not save config on exit: " + saveError, null);
                else
                    Log.Info("saved config on exit; game=" + _core.Config.Game);
            }
            catch (Exception ex)
            {
                Log.Error("save on exit threw", ex);
            }

            try { _core.Dispose(); } catch { }
            return 0;
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// Rebuild the settings window after a theme change.
        ///
        /// The palette is baked into controls as they are created, so recolouring a live window would
        /// mean restyling every control. Recreating it is simpler and guarantees a consistent result;
        /// the new window is positioned where the old one was and the Advanced section stays open.
        /// </summary>
        private static void RebuildWindowForTheme()
        {
            if (_window == null || _window.IsDisposed) return;

            Rectangle bounds = _window.WindowState == FormWindowState.Normal
                ? _window.Bounds
                : _window.RestoreBounds;
            bool advancedOpen = _window.IsAdvancedExpanded;
            bool wasVisible = Native.IsWindowVisible(_window.Handle);

            _window.Dispose();

            var rebuilt = new MainWindow(_core);
            rebuilt.MuteChanged += delegate { UpdateTrayState(); };
            rebuilt.ThemeChanged += delegate { RebuildWindowForTheme(); };
            _window = rebuilt;

            if (bounds.Width > 0 && bounds.Height > 0) _window.Bounds = bounds;
            if (advancedOpen) _window.SetAdvancedExpanded(true);

            if (wasVisible) Native.RestoreWindow(_window);
            Log.Info("window rebuilt for theme " + _core.Config.Theme);
        }

        private static void StartWatchingQuietly()
        {
            if (string.IsNullOrEmpty(_core.Config.ActiveLogPath()))
            {
                Log.Info("start-watching skipped: no log path configured");
                return;
            }
            if (!_core.Start())
            {
                Log.Error("start-watching failed: " + _core.StatusText, null);
            }
            UpdateTrayState();
        }

        private static void ShowSettings()
        {
            if (_window == null || _window.IsDisposed) return;
            Native.RestoreWindow(_window);
            _window.SyncNow();
        }

        private static void ToggleWatching()
        {
            if (_core.Running) _core.Stop();
            else StartWatchingQuietly();

            UpdateTrayState();
            if (_window != null && !_window.IsDisposed) _window.SyncNow();
        }

        /// <summary>Mute for a fixed duration chosen from the tray submenu.</summary>
        private static void MuteFor(MuteOptions.Option option)
        {
            _core.SetMute(MuteOptions.DeadlineFor(option.Duration));
            _core.Config.Save();
            Log.Info("muted for " + option.Label);
            UpdateTrayState();
            if (_window != null && !_window.IsDisposed) _window.SyncNow();
        }

        private static void Unmute()
        {
            _core.SetMute(0);
            _core.Config.Save();
            Log.Info("unmuted");
            UpdateTrayState();
            if (_window != null && !_window.IsDisposed) _window.SyncNow();
        }

        private static long NowUnix()
        {
            return MuteOptions.NowUnix();
        }

        private static void UpdateTrayState()
        {
            if (_tray == null) return;
            _tray.StartStopItem.Text = _core.Running ? "Stop watching" : "Start watching";

            var n = _core.Notifier;
            bool muted = n != null && n.IsMuted;

            // While muted, "Unmute now" appears and the submenu shows the deadline so the state is
            // obvious without opening the window.
            _tray.UnmuteItem.Visible = muted;
            _tray.MuteMenu.Text = muted
                ? "Mute for  (" + MuteOptions.DescribeRemaining(n.MuteUntilUnix) + ")"
                : "Mute for";
            _tray.MuteMenu.Checked = muted;

            string state = _core.Running ? "watching" : "stopped";
            if (muted) state += ", muted";
            _tray.SetTooltip("PoE Chat Notifier — " + state);
        }
    }
}
