using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PoeChatNotifier
{
    /// <summary>
    /// Native Explorer dialogs for picking a file or a folder.
    ///
    /// build.md §11.5 reported that the shell dialogs aborted the *Rust* process with 0xC0000409 on
    /// a normal, non-elevated launch, which is why that app shipped an in-app picker. That failure
    /// does not reproduce in this build: OpenFileDialog, FolderBrowserDialog and a raw
    /// IFileOpenDialog all opened, returned, and left the process alive (measured, not assumed).
    ///
    /// So the app uses the real Explorer dialogs the user asked for. They are still wrapped so that
    /// an environment where the dialog does fail produces a logged message instead of a crash.
    /// </summary>
    public static class FileDialogs
    {
        /// <summary>What the caller wants to browse.</summary>
        public enum Kind
        {
            /// <summary>A single existing file (the game log).</summary>
            File,
            /// <summary>A folder; UseFolderPathForFile turns a folder choice into a file inside it.</summary>
            Folder,
            /// <summary>A sound file, starting in a sensible place with a WAV/MP3 filter.</summary>
            SoundFile
        }

        public sealed class Result
        {
            public bool Accepted;
            public string Path;
            /// <summary>Set when the dialog could not be shown at all.</summary>
            public string Error;
        }

        /// <summary>
        /// Show the appropriate Explorer dialog.
        /// </summary>
        /// <param name="owner">Parent form, or null.</param>
        /// <param name="kind">Which dialog to use.</param>
        /// <param name="title">Dialog caption.</param>
        /// <param name="initial">
        /// Where to start: a file (its folder is used), or a folder. Falls back to a sensible default.
        /// </param>
        /// <param name="fileFilter">
        /// For <see cref="Kind.File"/>: Win32 filter pairs, e.g. { "Client.txt", "*.txt" }.
        /// </param>
        /// <param name="seedFileName">
        /// For <see cref="Kind.Folder"/>: the file the user is really after. When set, choosing a
        /// folder resolves to folder + this name if that file exists, so picking a folder for
        /// "Client.txt" lands on "&lt;folder&gt;\Client.txt" rather than a bare directory.
        /// </param>
        public static Result Show(IWin32Window owner, Kind kind, string title, string initial,
                                  string[] fileFilter, string seedFileName)
        {
            var result = new Result();
            try
            {
                switch (kind)
                {
                    case Kind.Folder:
                        ShowFolder(owner, title, initial, seedFileName, result);
                        break;
                    case Kind.SoundFile:
                        ShowFile(owner, title, initial, new[] { "Sound files (*.wav;*.mp3)", "*.wav;*.mp3", "All files (*.*)", "*.*" }, result);
                        break;
                    default:
                        ShowFile(owner, title, initial,
                                 fileFilter != null && fileFilter.Length >= 2
                                     ? new[] { "Game log (" + fileFilter[0] + ")", fileFilter[1], "All files (*.*)", "*.*" }
                                     : new[] { "All files (*.*)", "*.*" },
                                 result);
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Error("file dialog failed (" + kind + ")", ex);
                result.Error = ex.Message;
                result.Accepted = false;
            }
            return result;
        }

        private static void ShowFile(IWin32Window owner, string title, string initial, string[] filterPairs, Result result)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = title;
                dlg.CheckFileExists = true;
                dlg.CheckPathExists = true;
                dlg.DereferenceLinks = true;
                dlg.RestoreDirectory = true;

                // Build the filter string from label/pattern pairs.
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i + 1 < filterPairs.Length; i += 2)
                {
                    if (sb.Length > 0) sb.Append('|');
                    sb.Append(filterPairs[i]).Append('|').Append(filterPairs[i + 1]);
                }
                dlg.Filter = sb.ToString();

                string dir = DirectoryOf(initial);
                if (dir != null) dlg.InitialDirectory = dir;
                string name = FileOf(initial);
                if (name != null) dlg.FileName = name;

                if (dlg.ShowDialog(owner) == DialogResult.OK)
                {
                    result.Accepted = true;
                    result.Path = dlg.FileName;
                }
            }
        }

        private static void ShowFolder(IWin32Window owner, string title, string initial, string seedFileName, Result result)
        {
            string startDir = DirectoryOf(initial);
            if (startDir == null)
            {
                try { if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial)) startDir = initial; } catch { }
            }

            string filterLabel = string.IsNullOrEmpty(seedFileName) ? "Files and folders" : seedFileName;
            string filterSpec = string.IsNullOrEmpty(seedFileName) ? "*.*" : "*.txt";

            // A normal Explorer file dialog with an explicit filter. The user navigates into the
            // folder they want and picks any file in it; we use that file's folder. See the comment
            // on VistaFolderPicker for why FOS_PICKFOLDERS is avoided.
            string picked = VistaFolderPicker.PickFile(
                owner == null ? IntPtr.Zero : ((Control)owner).Handle, title, startDir, filterLabel, filterSpec);

            if (picked == null)
            {
                // Cancelled, or the modern dialog is unavailable on this build.
                if (VistaFolderPicker.IsAvailable) return;
                LegacyFolderPick(owner, title, startDir, seedFileName, result);
                return;
            }

            string dir;
            try { dir = Directory.Exists(picked) ? picked : Path.GetDirectoryName(picked); }
            catch { dir = null; }
            if (string.IsNullOrEmpty(dir)) return;

            // If the user happened to pick the exact seed file, keep that file.
            try
            {
                if (!Directory.Exists(picked) &&
                    !string.IsNullOrEmpty(seedFileName) &&
                    string.Equals(Path.GetFileName(picked), seedFileName, StringComparison.OrdinalIgnoreCase))
                {
                    result.Accepted = true;
                    result.Path = picked;
                    return;
                }
            }
            catch { }

            Complete(result, dir, seedFileName);
        }

        /// <summary>Fallback for builds without IFileOpenDialog; never the first choice.</summary>
        private static void LegacyFolderPick(IWin32Window owner, string title, string startDir, string seedFileName, Result result)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = title;
                dlg.ShowNewFolderButton = false;
                dlg.RootFolder = Environment.SpecialFolder.MyComputer;
                if (startDir != null) dlg.SelectedPath = startDir;
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                Complete(result, dlg.SelectedPath, seedFileName);
            }
        }

        /// <summary>Turns a chosen folder into the file the app actually needs, when possible.</summary>
        private static void Complete(Result result, string chosen, string seedFileName)
        {
            if (!string.IsNullOrEmpty(seedFileName))
            {
                string candidate = Path.Combine(chosen, seedFileName);
                if (File.Exists(candidate))
                {
                    result.Accepted = true;
                    result.Path = candidate;
                    return;
                }
            }
            result.Accepted = true;
            result.Path = chosen;
        }

        /// <summary>Best starting folder for the log picker, given the current settings.</summary>
        public static string SuggestedLogStart(string currentPath, string game)
        {
            if (!string.IsNullOrEmpty(currentPath) && FileOf(currentPath) != null) return currentPath;
            string detected = GamePaths.Detect(game);
            if (detected != null) return detected;
            foreach (string c in GamePaths.CandidatesFor(game))
            {
                string d = DirectoryOf(c);
                if (d != null) return d;
            }
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        /// <summary>Best starting folder for the sound picker.</summary>
        public static string SuggestedSoundStart(string currentPath)
        {
            if (!string.IsNullOrEmpty(currentPath))
            {
                string p = Path.IsPathRooted(currentPath) ? currentPath : Path.Combine(SoundPaths.ExeDirectory, currentPath);
                if (DirectoryOf(p) != null) return p;
            }
            // Prefer a sounds\ folder beside the exe, then the exe folder itself.
            string sounds = Path.Combine(SoundPaths.ExeDirectory, "sounds");
            try { if (Directory.Exists(sounds)) return sounds; } catch { }
            return SoundPaths.ExeDirectory;
        }

        /// <summary>Folder part of a path, when it exists; null otherwise.</summary>
        private static string DirectoryOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                if (Directory.Exists(path)) return path;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
            }
            catch { }
            return null;
        }

        /// <summary>File-name part, when the path looks like a file.</summary>
        private static string FileOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                if (Directory.Exists(path)) return null;
                string name = Path.GetFileName(path);
                return string.IsNullOrEmpty(name) ? null : name;
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// The modern Explorer-style picker built on <c>IFileOpenDialog</c>.
    ///
    /// Important: this does NOT use <c>FOS_PICKFOLDERS</c>. With that flag the shell refuses
    /// <c>SetFileTypes</c> (E_UNEXPECTED) and then renders "No items match your search" for folders
    /// that plainly contain files — measured against a real folder that Explorer shows fine. Using
    /// an ordinary file dialog with an explicit "*.*" filter lists everything, is familiar, and the
    /// caller takes the chosen file's folder. Typed COM interop keeps the vtable order fixed.
    /// </summary>
    public static class VistaFolderPicker
    {
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_FILEMUSTEXIST = 0x00001000;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;
        private const int SIGDN_FILESYSPATH = unchecked((int)0x80058000);
        private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

        /// <summary>False when this Windows build cannot create the COM object at all.</summary>
        public static bool IsAvailable
        {
            get
            {
                try
                {
                    var d = new FileOpenDialogRCW();
                    Marshal.ReleaseComObject(d);
                    return true;
                }
                catch { return false; }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COMDLG_FILTERSPEC
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string pszName;
            [MarshalAs(UnmanagedType.LPWStr)] public string pszSpec;
        }

        /// <summary>
        /// Show a file dialog and return the chosen file's path, or null when cancelled. The caller
        /// turns that into a folder.
        /// </summary>
        /// <param name="filterLabel">Filter label, e.g. "Game logs".</param>
        /// <param name="filterSpec">Filter pattern, e.g. "*.txt".</param>
        public static string PickFile(IntPtr owner, string title, string startDir, string filterLabel, string filterSpec)
        {
            FileOpenDialogRCW dlg = new FileOpenDialogRCW();
            IntPtr specs = IntPtr.Zero;
            try
            {
                var fd = (IFileDialog)dlg;

                if (!string.IsNullOrEmpty(title))
                {
                    try { fd.SetTitle(title); } catch { }
                }

                uint opts;
                fd.GetOptions(out opts);
                fd.SetOptions((opts | FOS_FORCEFILESYSTEM | FOS_FILEMUSTEXIST | FOS_PATHMUSTEXIST));

                int specSize = Marshal.SizeOf(typeof(COMDLG_FILTERSPEC));
                specs = Marshal.AllocCoTaskMem(specSize * 2);
                var all = new COMDLG_FILTERSPEC { pszName = "All files (*.*)", pszSpec = "*.*" };
                var only = new COMDLG_FILTERSPEC
                {
                    pszName = string.IsNullOrEmpty(filterLabel) ? "Matching files" : filterLabel + " (" + filterSpec + ")",
                    pszSpec = string.IsNullOrEmpty(filterSpec) ? "*.*" : filterSpec
                };
                Marshal.StructureToPtr(all, specs, false);
                Marshal.StructureToPtr(only, IntPtr.Add(specs, specSize), false);
                fd.SetFileTypes(2, specs);
                fd.SetFileTypeIndex(1);

                if (!string.IsNullOrEmpty(startDir))
                {
                    try
                    {
                        if (Directory.Exists(startDir))
                        {
                            IShellItem folder;
                            if (SHCreateItemFromParsingName(startDir, IntPtr.Zero, typeof(IShellItem).GUID, out folder) == 0)
                            {
                                fd.SetFolder(folder);
                                Marshal.ReleaseComObject(folder);
                            }
                        }
                    }
                    catch { }
                }

                int hr = fd.Show(owner);
                if (hr != 0)
                {
                    if (hr != ERROR_CANCELLED) Log.Error("IFileOpenDialog.Show returned 0x" + hr.ToString("X8"), null);
                    return null;
                }

                IShellItem item;
                if (fd.GetResult(out item) != 0 || item == null) return null;
                try
                {
                    IntPtr psz;
                    if (item.GetDisplayName(SIGDN_FILESYSPATH, out psz) != 0 || psz == IntPtr.Zero) return null;
                    try { return Marshal.PtrToStringUni(psz); }
                    finally { Marshal.FreeCoTaskMem(psz); }
                }
                finally { Marshal.ReleaseComObject(item); }
            }
            finally
            {
                if (specs != IntPtr.Zero) Marshal.FreeCoTaskMem(specs);
                Marshal.ReleaseComObject(dlg);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            out IShellItem ppv);

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class FileOpenDialogRCW { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            // IModalWindow
            [PreserveSig] int Show(IntPtr parent);
            // IFileDialog
            [PreserveSig] int SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            [PreserveSig] int SetFileTypeIndex(uint iFileType);
            [PreserveSig] int GetFileTypeIndex(out uint piFileType);
            [PreserveSig] int Advise(IntPtr pfde, out uint pdwCookie);
            [PreserveSig] int Unadvise(uint dwCookie);
            [PreserveSig] int SetOptions(uint fos);
            [PreserveSig] int GetOptions(out uint pfos);
            [PreserveSig] int SetDefaultFolder(IShellItem psi);
            [PreserveSig] int SetFolder(IShellItem psi);
            [PreserveSig] int GetFolder(out IShellItem ppsi);
            [PreserveSig] int GetCurrentSelection(out IShellItem ppsi);
            [PreserveSig] int SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            [PreserveSig] int GetFileName(out IntPtr pszName);
            [PreserveSig] int SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            [PreserveSig] int SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            [PreserveSig] int SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            [PreserveSig] int GetResult(out IShellItem ppsi);
            [PreserveSig] int AddPlace(IShellItem psi, int fdap);
            [PreserveSig] int SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            [PreserveSig] int Close(int hr);
            [PreserveSig] int SetClientGuid(ref Guid guid);
            [PreserveSig] int ClearClientData();
            [PreserveSig] int SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetParent(out IShellItem ppsi);
            [PreserveSig] int GetDisplayName(int sigdnName, out IntPtr ppszName);
            [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
        }
    }

    /// <summary>The tray icon: a small borderless Window used for the NotifyIcon's message pump.</summary>
    public sealed class TrayHost : Form
    {
        public NotifyIcon TrayIcon { get; private set; }
        public ToolStripMenuItem StartStopItem { get; private set; }
        public ToolStripMenuItem MuteItem { get; private set; }
        public ToolStripMenuItem MuteMenu { get; private set; }
        public ToolStripMenuItem UnmuteItem { get; private set; }
        public ToolStripMenuItem ShowItem { get; private set; }
        public ToolStripMenuItem ExitItem { get; private set; }

        public event EventHandler ShowSettingsRequested;
        public event EventHandler ToggleWatchingRequested;
        public event EventHandler TestRequested;
        /// <summary>Raised with the chosen <see cref="MuteOptions.Option"/>.</summary>
        public event Action<MuteOptions.Option> MuteForRequested;
        public event EventHandler UnmuteRequested;

        public TrayHost()
        {
            // This form exists only to own the message loop and the NotifyIcon. It must never be
            // visible to the user or to alt-tab.
            //
            // Do not rely on Opacity = 0 / tiny Size = 1: WinForms enforces a minimum tracking size
            // of about 160x27 and snaps the window there, and a layered window is still an
            // alt-tab candidate, so a ghost window appeared next to the settings window and stayed
            // after the settings window was hidden. Instead the window is cloaked, which removes it
            // from alt-tab and DWM entirely while leaving it a valid parent for the icon.
            ShowInTaskbar = false;
            ShowIcon = false;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Minimized;
            Opacity = 0;
            Size = new Size(1, 1);
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);   // off any real monitor, as a second line of defence
            Text = "";                              // never give it an alt-tab caption

            TrayIcon = new NotifyIcon();
            TrayIcon.Icon = AppIcon.CreateTrayIcon(16, false);
            TrayIcon.Text = "PoE Chat Notifier";
            TrayIcon.Visible = true;

            var menu = new ContextMenuStrip();
            ShowItem = new ToolStripMenuItem("Settings", null, (s, e) => Fire(ShowSettingsRequested));
            ShowItem.Font = new Font(ShowItem.Font, FontStyle.Bold);
            StartStopItem = new ToolStripMenuItem("Stop watching", null, (s, e) => Fire(ToggleWatchingRequested));
            // "Unmute" only makes sense while muted; it is shown/hidden from Program.UpdateTrayState.
            UnmuteItem = new ToolStripMenuItem("Unmute now", null, (s, e) => Fire(UnmuteRequested));
            UnmuteItem.Visible = false;

            // "Mute for" nests the duration list, as requested.
            MuteMenu = new ToolStripMenuItem("Mute for");
            foreach (MuteOptions.Option option in MuteOptions.All)
            {
                MuteOptions.Option captured = option;
                var item = new ToolStripMenuItem(captured.Label, null,
                    (s, e) => { if (MuteForRequested != null) MuteForRequested(captured); });
                MuteMenu.DropDownItems.Add(item);
            }
            MuteItem = MuteMenu;

            var testItem = new ToolStripMenuItem("Test sound", null, (s, e) => Fire(TestRequested));
            ExitItem = new ToolStripMenuItem("Exit", null, (s, e) => Application.Exit());

            menu.Items.Add(ShowItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(StartStopItem);
            menu.Items.Add(UnmuteItem);
            menu.Items.Add(MuteMenu);
            menu.Items.Add(testItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(ExitItem);

            TrayIcon.ContextMenuStrip = menu;

            TrayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) Fire(ShowSettingsRequested);
            };
            TrayIcon.DoubleClick += (s, e) => Fire(ShowSettingsRequested);

            // §11.1: Shell_NotifyIcon silently fails in cloud-synced folders. Report it rather
            // than letting the user wonder where the icon went.
            Load += (s, e) => VerifyRegistration();

            // Cloak the host window as soon as it has a handle: this is what actually keeps it out
            // of alt-tab and off the screen.
            HandleCreated += delegate
            {
                GuardAgainstShow();
                CloakHost();
            };
            Load += delegate { CloakHost(); };
        }

        /// <summary>
        /// DWMWA_CLOAK hides a window from alt-tab, the taskbar preview and the compositor while the
        /// window remains alive and can still own child windows and message loops.
        /// </summary>
        private const int DWMWA_CLOAK = 13;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CallWindowProc(IntPtr prev, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const int GWLP_WNDPROC = -4;
        private const uint WM_SHOWWINDOW = 0x0018;

        private WndProcDelegate _hostProc;
        private IntPtr _prevProc = IntPtr.Zero;

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;

        public void CloakHost()
        {
            if (!IsHandleCreated) return;
            try
            {
                int value = 1;
                int hr = DwmSetWindowAttribute(Handle, DWMWA_CLOAK, ref value, sizeof(int));
                if (hr != 0) Log.Error("DWM cloak failed 0x" + hr.ToString("X8"), null);
            }
            catch (Exception ex)
            {
                Log.Error("DWM cloak threw", ex);
            }

            // Belt and braces: keep it parked off-screen without activating it.
            try
            {
                SetWindowPos(Handle, IntPtr.Zero, -32000, -32000, 0, 0,
                    SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            }
            catch { }
        }

        /// <summary>
        /// Stop the host being a visible top-level window. Used by Program whenever WinForms tries to
        /// show the host (Application.Run(form) shows its main form).
        /// </summary>
        public void HideAsTrayHost()
        {
            if (!IsHandleCreated) return;
            Native.HideWindow(this);
            CloakHost();
        }

        /// <summary>
        /// Installs a window proc that refuses WM_SHOWWINDOW. Even if some code path asks WinForms to
        /// show the host, the window never becomes visible and so never enters alt-tab.
        /// </summary>
        public void GuardAgainstShow()
        {
            if (!IsHandleCreated || _prevProc != IntPtr.Zero) return;
            try
            {
                _hostProc = HostWndProc;
                _prevProc = GetWindowLongPtr(Handle, GWLP_WNDPROC);
                SetWindowLongPtrW(Handle, GWLP_WNDPROC, Marshal.GetFunctionPointerForDelegate(_hostProc));
            }
            catch (Exception ex)
            {
                Log.Error("could not install tray host guard", ex);
            }
        }

        private IntPtr HostWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            // wParam != 0 means "show". Swallow it: this window must never be shown.
            if (msg == WM_SHOWWINDOW && wParam != IntPtr.Zero)
            {
                return IntPtr.Zero;
            }
            return CallWindowProc(_prevProc, hWnd, msg, wParam, lParam);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int index, IntPtr newLong);

        private void Fire(EventHandler h)
        {
            if (h != null) h(this, EventArgs.Empty);
        }

        /// <summary>NotifyIcon.Text is limited to 63 characters; longer strings throw.</summary>
        public void SetTooltip(string text)
        {
            if (TrayIcon == null) return;
            if (text != null && text.Length > 63) text = text.Substring(0, 63);
            TrayIcon.Text = text;
        }

        private void VerifyRegistration()
        {
            string exeDir = SoundPaths.ExeDirectory;
            string provider;
            if (GamePaths.IsCloudSyncedPath(exeDir, out provider))
            {
                Log.Error("exe is inside a " + provider + " folder: the tray icon may silently fail", null);
                TrayIcon.BalloonTipTitle = "Tray icon may not appear";
                TrayIcon.BalloonTipText =
                    "PoE Chat Notifier is running from a " + provider + " folder, which can stop Windows " +
                    "from adding the tray icon.\n\nMove the .exe to a local folder such as C:\\Tools\\PoeChatNotifier.";
                TrayIcon.BalloonTipIcon = ToolTipIcon.Warning;
                try { TrayIcon.ShowBalloonTip(8000); } catch { }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (TrayIcon != null)
                {
                    TrayIcon.Visible = false;
                    TrayIcon.Dispose();
                    TrayIcon = null;
                }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>Programmatic tray icon so the app ships no binary asset it cannot rebuild.</summary>
    public static class AppIcon
    {
        public static Icon CreateTrayIcon(int size, bool muteds)
        {
            try
            {
                using (var bmp = new Bitmap(size, size))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.Clear(Color.Transparent);

                        // A speech bubble: a rounded rect with a tail, drawn so it stays legible at 16px.
                        var body = new Rectangle(0, 1, size - 1, size - 4);
                        using (var fill = new SolidBrush(muteds ? Color.FromArgb(150, 150, 150) : Color.FromArgb(214, 168, 92)))
                        using (var pen = new Pen(Color.FromArgb(60, 45, 25), Math.Max(1f, size / 16f)))
                        {
                            g.FillEllipse(fill, body);
                            g.DrawEllipse(pen, body);
                        }
                        using (var tail = new SolidBrush(muteds ? Color.FromArgb(150, 150, 150) : Color.FromArgb(214, 168, 92)))
                        {
                            var pts = new[]
                            {
                                new PointF(size * 0.22f, size * 0.70f),
                                new PointF(size * 0.10f, size * 0.98f),
                                new PointF(size * 0.50f, size * 0.78f)
                            };
                            g.FillPolygon(tail, pts);
                        }
                        using (var glyph = new Font("Segoe UI", size * 0.42f, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var tb = new SolidBrush(Color.FromArgb(40, 30, 15)))
                        {
                            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                            g.DrawString("!", glyph, tb, new RectangleF(0, 0, size, size * 0.86f), sf);
                        }
                    }

                    // GetHicon round-trips through CreateIconFromResource so the handle is owned.
                    using (var icon = Icon.FromHandle(bmp.GetHicon()))
                    {
                        return (Icon)icon.Clone();
                    }
                }
            }
            catch
            {
                return SystemIcons.Application;
            }
        }
    }
}
