using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PoeChatNotifier
{
    /// <summary>Win32 calls the app needs directly. Kept in one place so the P/Invokes are auditable.</summary>
    public static class Native
    {
        public const int SW_HIDE = 0;
        public const int SW_SHOW = 5;
        public const int SW_RESTORE = 9;

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        /// <summary>
        /// Hide a window with Win32. build.md §11.3 records that the UI-framework equivalents either
        /// crashed (Visible=false) or wedged the event loop (Minimized=true); ShowWindow(SW_HIDE)
        /// removes the window from the taskbar and alt-tab while the process, tray icon and
        /// background notifications all survive.
        /// </summary>
        public static void HideWindow(Form f)
        {
            if (f != null && f.IsHandleCreated) ShowWindow(f.Handle, SW_HIDE);
        }

        /// <summary>Restore after a hide (§11.3): SHOW + RESTORE + foreground.</summary>
        public static void RestoreWindow(Form f)
        {
            if (f == null) return;
            if (!f.IsHandleCreated) f.Show();
            ShowWindow(f.Handle, SW_SHOW);
            ShowWindow(f.Handle, SW_RESTORE);
            SetForegroundWindow(f.Handle);
        }
    }

    /// <summary>
    /// File logger. A GUI app must never write to stderr: the original crashed with
    /// "failed printing to stderr: The pipe is being closed" when its launcher closed the pipe
    /// (§11.3). Everything goes to a file instead.
    /// </summary>
    public static class Log
    {
        private static readonly object Sync = new object();
        private static string _path;
        public static bool Verbose;

        public static void Init(string path)
        {
            _path = path;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                // Keep the log bounded across runs.
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    try { File.Delete(path + ".1"); } catch { }
                    try { File.Move(path, path + ".1"); } catch { }
                }
            }
            catch { }
        }

        public static void Info(string message)
        {
            Write("INFO", message);
        }

        public static void Debug(string message)
        {
            if (Verbose) Write("DEBUG", message);
        }

        public static void Error(string message, Exception ex)
        {
            Write("ERROR", message + (ex == null ? "" : " — " + ex.GetType().Name + ": " + ex.Message));
        }

        private static void Write(string level, string message)
        {
            if (_path == null) return;
            try
            {
                lock (Sync)
                {
                    File.AppendAllText(_path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + level + "] " + message + Environment.NewLine);
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// Locating the game log. Mirrors what existing PoE tools do, plus an explicit warning for the
    /// OneDrive problem that cost the original implementation the most time (build.md §11.1).
    /// </summary>
    public static class GamePaths
    {
        /// <summary>Standard install locations, most likely first.</summary>
        public static string[] CandidatesFor(string game)
        {
            var list = new System.Collections.Generic.List<string>();
            bool poe2 = string.Equals(game, "poe2", StringComparison.OrdinalIgnoreCase);
            string sub = poe2 ? "Path of Exile 2" : "Path of Exile";

            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            // Standalone client
            list.Add(Path.Combine(pf, @"Grinding Gear Games", sub, @"logs\Client.txt"));
            list.Add(Path.Combine(pf86, @"Grinding Gear Games", sub, @"logs\Client.txt"));
            // Steam defaults
            list.Add(Path.Combine(pf86, @"Steam\steamapps\common", sub, @"logs\Client.txt"));
            list.Add(Path.Combine(pf, @"Steam\steamapps\common", sub, @"logs\Client.txt"));

            // Extra Steam libraries (e.g. the H: drive library on this machine)
            foreach (string lib in SteamLibraries())
            {
                list.Add(Path.Combine(lib, @"steamapps\common", sub, @"logs\Client.txt"));
                list.Add(Path.Combine(lib, @"SteamLibrary\steamapps\common", sub, @"logs\Client.txt"));
            }

            // Epic
            list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                  @"Epic Games", sub, @"logs\Client.txt"));

            return list.ToArray();
        }

        private static System.Collections.Generic.List<string> SteamLibraries()
        {
            var libs = new System.Collections.Generic.List<string>();
            try
            {
                string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string vdf = Path.Combine(pf86, @"Steam\steamapps\libraryfolders.vdf");
                if (!File.Exists(vdf)) return libs;

                foreach (string line in File.ReadAllLines(vdf))
                {
                    int i = line.IndexOf("\"path\"", StringComparison.OrdinalIgnoreCase);
                    if (i < 0) continue;
                    int first = line.IndexOf('"', i + 6);
                    if (first < 0) continue;
                    int second = line.IndexOf('"', first + 1);
                    if (second < 0) continue;
                    string p = line.Substring(first + 1, second - first - 1).Replace(@"\\", @"\");
                    if (Directory.Exists(p)) libs.Add(p);
                }
            }
            catch { }
            return libs;
        }

        /// <summary>First existing standard path, or null.</summary>
        public static string Detect(string game)
        {
            foreach (string c in CandidatesFor(game))
            {
                try { if (File.Exists(c)) return c; } catch { }
            }
            return null;
        }

        /// <summary>
        /// §11.1: Shell_NotifyIcon silently refuses to add an icon when the exe lives in a
        /// cloud-synced folder. Detect it and warn early instead of letting the user chase ghosts.
        /// </summary>
        public static bool IsCloudSyncedPath(string path, out string provider)
        {
            provider = null;
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.ToLowerInvariant();
            if (p.Contains(@"\onedrive")) { provider = "OneDrive"; return true; }
            if (p.Contains(@"\dropbox")) { provider = "Dropbox"; return true; }
            if (p.Contains(@")\google drive") || p.Contains(@"\google drive")) { provider = "Google Drive"; return true; }
            if (p.Contains(@"\icloud")) { provider = "iCloud Drive"; return true; }
            return false;
        }

        /// <summary>Where the config lives: beside the exe when writable, else %LOCALAPPDATA%.</summary>
        public static string ConfigFilePath()
        {
            string exeDir = SoundPaths.ExeDirectory;
            string beside = Path.Combine(exeDir, "poe-chat-notifier.toml");

            try
            {
                // Probe writability without clobbering an existing config.
                string probe = Path.Combine(exeDir, ".write-probe-" + Guid.NewGuid().ToString("N"));
                using (var fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.WriteByte(0);
                }
                File.Delete(probe);
                return beside;
            }
            catch
            {
                string appData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PoeChatNotifier");
                return Path.Combine(appData, "poe-chat-notifier.toml");
            }
        }
    }
}
