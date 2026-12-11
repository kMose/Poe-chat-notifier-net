using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PoeChatNotifier
{
    /// <summary>
    /// The settings window (build.md §10).
    ///
    /// It is a normal Form, but the app lives in the tray: closing it hides it (SW_HIDE, §11.3)
    /// rather than exiting, so it never holds a taskbar slot while idle.
    /// </summary>
    public sealed class MainWindow : Form
    {
        private readonly AppCore _core;
        private readonly Timer _uiTimer;

        // Top: log source
        private RadioButton _rbPoe1;
        private RadioButton _rbPoe2;
        private TextBox _txtLogPath;
        private Button _btnBrowse;
        private Button _btnBrowseFolder;
        private Button _btnDetect;
        private Button _btnStartStop;

        // Advanced (collapsed)
        private GroupBox _grpAdvanced;
        private NumericUpDown _numPollMs;
        private CheckBox _chkStartOnLaunch;
        private CheckBox _chkMinimizeToTray;
        private CheckBox _chkDebugLog;
        private TextBox _txtConfigPath;
        private TextBox _txtCharacterNames;
        private NumericUpDown _numMasterVolume;
        private NumericUpDown _numGlobalCooldown;

        // Left: rule list
        private ListView _lvRules;
        private Button _btnAdd;
        private Button _btnEdit;
        private Button _btnDuplicate;
        private Button _btnDelete;
        private Button _btnTest;
        private Button _btnUp;
        private Button _btnDown;

        // Right: editor
        private Panel _pnlEditor;
        private Label _lblNoSelection;
        private TextBox _txtName;
        private TextBox _txtKeywords;
        private ComboBox _cboChannel;
        private CheckBox _chkMatchAll;
        private TextBox _txtFromPlayer;
        private TextBox _txtSoundPath;
        private Button _btnBrowseSound;
        private Button _btnBrowseSoundFolder;
        private Button _btnClearSound;
        private NumericUpDown _numRuleVolume;
        private NumericUpDown _numCooldown;
        private CheckBox _chkEnabled;
        private Button _btnApply;

        // Bottom: match log
        private ListView _lvEvents;

        // Status bar
        private StatusStrip _status;
        private ToolStripStatusLabel _stState;
        private ToolStripStatusLabel _stLines;
        private ToolStripStatusLabel _stResets;
        private ToolStripStatusLabel _stEvents;
        private ToolStripStatusLabel _stCensus;
        private ToolStripStatusLabel _stMute;
        private ToolStripDropDownButton _btnMuteFor;
        private ToolStripButton _btnUnmute;

        private int _editingIndex = -1;
        private bool _loading;

        public MainWindow(AppCore core)
        {
            _core = core;

            Text = "PoE Chat Notifier";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(920, 620);
            Size = new Size(1080, 760);
            KeyPreview = true;
            ShowInTaskbar = true;   // only visible while the window is shown; hidden = no taskbar slot
            StartPosition = FormStartPosition.CenterScreen;

            BuildUi();
            BindConfig();
            RefreshRuleList();
            SelectRule(0);

            _uiTimer = new Timer();
            _uiTimer.Interval = 500;
            _uiTimer.Tick += delegate { RefreshLive(); };
            _uiTimer.Start();

            FormClosing += OnFormClosing;

            HandleCreated += delegate
            {
                // Build the icon once we have a handle. Icon.FromHandle owns a GDI handle that must
                // outlive the window, so it is cached on the form.
                _icon = AppIcon.CreateTrayIcon(32, false);
                if (_icon != null) Icon = _icon;
            };
        }

        private Icon _icon;

        // ======================================================================
        //  UI construction
        // ======================================================================

        private void BuildUi()
        {
            SuspendLayout();

            // ---------------- top bar ----------------
            var top = new TableLayoutPanel();
            top.Dock = DockStyle.Top;
            top.AutoSize = true;
            top.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            top.ColumnCount = 7;
            top.RowCount = 3;
            top.Padding = new Padding(8, 8, 8, 4);
            // Every row must be AutoSize so the "Advanced" group grows the bar when opened; with no
            // explicit styles the rows default to Absolute(0) and the group gets no height.
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var lblSource = new Label { Text = "Log source:", AutoSize = true, Anchor = AnchorStyles.Left };

            _rbPoe1 = new RadioButton { Text = "PoE 1", AutoSize = true, Checked = true };
            _rbPoe2 = new RadioButton { Text = "PoE 2", AutoSize = true };
            var flpRadio = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            flpRadio.Controls.Add(_rbPoe1);
            flpRadio.Controls.Add(_rbPoe2);

            _txtLogPath = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 4, 4) };
            _btnBrowse = MakeTextButton("Browse file");
            _btnBrowseFolder = MakeTextButton("Browse folder");
            _btnDetect = new Button { Text = "Detect", AutoSize = true, Margin = new Padding(2) };
            _btnStartStop = new Button { Text = "Start", AutoSize = true, Width = 90, Margin = new Padding(2) };
            var tip = new ToolTip();
            tip.SetToolTip(_btnBrowse, "Open the Windows file picker to choose Client.txt");
            tip.SetToolTip(_btnBrowseFolder, "Choose the game's 'logs' folder; Client.txt inside it is used");

            top.Controls.Add(lblSource, 0, 0);
            top.Controls.Add(flpRadio, 1, 0);
            top.Controls.Add(_txtLogPath, 2, 0);
            top.Controls.Add(_btnBrowse, 3, 0);
            top.Controls.Add(_btnBrowseFolder, 4, 0);
            top.Controls.Add(_btnDetect, 5, 0);
            top.Controls.Add(_btnStartStop, 6, 0);

            var lblAdv = new Label { Text = "Advanced", AutoSize = true, Font = new Font(Font, FontStyle.Bold) };

            // Advanced group, collapsed by default.
            //
            // Sizing note: this lives in a Dock=Top/AutoSize TableLayoutPanel, so it must report a
            // real preferred height. A GroupBox never does that reliably, and Dock=Fill inside an
            // AutoSize row resolves to whatever height is left — which is why the bottom row used
            // to be clipped. The group is therefore Dock=Top + AutoSize, sized by its inner table
            // (grown to its children, with a lowest row that takes up the slack), and floored by an
            // explicit MinimumSize so it can never collapse below the controls it holds.
            _grpAdvanced = new GroupBox
            {
                Text = "Advanced",
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Visible = false,
                Padding = new Padding(8, 4, 8, 6),
                Margin = new Padding(0, 2, 0, 2)
            };

            var adv = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 4,
                RowCount = 5,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            adv.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            adv.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            adv.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            adv.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int r = 0; r < 4; r++) adv.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            adv.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // config path soaks up slack

            adv.Controls.Add(new Label { Text = "Poll interval (ms):", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _numPollMs = new NumericUpDown { Minimum = 50, Maximum = 2000, Increment = 50, Width = 80, Anchor = AnchorStyles.Left };
            adv.Controls.Add(_numPollMs, 1, 0);
            adv.Controls.Add(new Label { Text = "Master volume (%):", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 0);
            _numMasterVolume = new NumericUpDown { Minimum = 0, Maximum = 100, Width = 80, Anchor = AnchorStyles.Left };
            adv.Controls.Add(_numMasterVolume, 3, 0);

            adv.Controls.Add(new Label { Text = "Global cooldown (ms):", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            _numGlobalCooldown = new NumericUpDown { Minimum = 0, Maximum = 60000, Increment = 100, Width = 80, Anchor = AnchorStyles.Left };
            adv.Controls.Add(_numGlobalCooldown, 1, 1);

            var chkFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 2)
            };
            _chkStartOnLaunch = new CheckBox { Text = "Start watching on launch", AutoSize = true, Margin = new Padding(0, 3, 18, 3) };
            _chkMinimizeToTray = new CheckBox { Text = "Minimize to tray", AutoSize = true, Margin = new Padding(0, 3, 18, 3) };
            _chkDebugLog = new CheckBox { Text = "Debug log", AutoSize = true, Margin = new Padding(0, 3, 18, 3) };
            chkFlow.Controls.Add(_chkStartOnLaunch);
            chkFlow.Controls.Add(_chkMinimizeToTray);
            chkFlow.Controls.Add(_chkDebugLog);
            adv.Controls.Add(chkFlow, 0, 2);
            adv.SetColumnSpan(chkFlow, 4);

            adv.Controls.Add(new Label { Text = "Config file:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
            _txtConfigPath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Margin = new Padding(3, 4, 3, 4) };
            adv.Controls.Add(_txtConfigPath, 1, 3);
            // Column 1 is a fixed-width column (the spin boxes) and column 3 takes the remaining
            // width, so the path box has to span both to stay useful.
            adv.SetColumnSpan(_txtConfigPath, 3);

            // Own character name(s). Lines spoken by these are ignored completely, so a rule can
            // never notify you about your own messages.
            adv.Controls.Add(new Label { Text = "My character(s):", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 4);
            _txtCharacterNames = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 4, 3, 4) };
            adv.Controls.Add(_txtCharacterNames, 1, 4);
            adv.SetColumnSpan(_txtCharacterNames, 3);
            var charTip = new ToolTip();
            charTip.SetToolTip(_txtCharacterNames,
                "Comma-separated, case-insensitive. Lines spoken by these characters never trigger a rule " +
                "or a sound. A trailing * matches a prefix, e.g. Ben*.");
            _txtCharacterNames.Leave += delegate { OnSettingsChanged(); };
            _txtCharacterNames.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { OnSettingsChanged(); e.SuppressKeyPress = true; }
            };

            _grpAdvanced.Controls.Add(adv);
            top.Controls.Add(_grpAdvanced, 0, 2);
            top.SetColumnSpan(_grpAdvanced, 7);

            var lnkAdv = new LinkLabel { Text = "Show advanced options", AutoSize = true, Margin = new Padding(2) };
            lnkAdv.LinkClicked += (s, e) =>
            {
                _grpAdvanced.Visible = !_grpAdvanced.Visible;
                lnkAdv.Text = _grpAdvanced.Visible ? "Hide advanced options" : "Show advanced options";

                // Changing Visible on an AutoSize child does not always re-run the parent's layout,
                // which is what left the group clipped. Force the chain to re-measure.
                _grpAdvanced.PerformLayout();
                top.PerformLayout();
                PerformLayout();
                Refresh();
            };
            top.Controls.Add(lnkAdv, 0, 1);
            top.SetColumnSpan(lnkAdv, 2);

            // ---------------- main split ----------------
            var split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            split.SplitterDistance = 420;
            split.Panel1MinSize = 240;
            split.Panel2MinSize = 120;

            BuildRulesPane(split.Panel1);
            BuildEventPane(split.Panel2);

            // ---------------- status bar ----------------
            _status = new StatusStrip();
            _stState = new ToolStripStatusLabel("Stopped") { BorderSides = ToolStripStatusLabelBorderSides.Right };
            _stLines = new ToolStripStatusLabel("lines 0") { BorderSides = ToolStripStatusLabelBorderSides.Right };
            _stResets = new ToolStripStatusLabel("resets 0") { BorderSides = ToolStripStatusLabelBorderSides.Right };
            _stEvents = new ToolStripStatusLabel("events 0") { BorderSides = ToolStripStatusLabelBorderSides.Right };
            _stCensus = new ToolStripStatusLabel("") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            _stMute = new ToolStripStatusLabel("") { ForeColor = SystemColors.ControlText };

            // Status-bar mute chooser: the same fixed durations as the tray submenu, so the window
            // and the tray offer one set of options.
            _btnMuteFor = new ToolStripDropDownButton("Mute for");
            _btnMuteFor.ShowDropDownArrow = true;
            foreach (MuteOptions.Option option in MuteOptions.All)
            {
                MuteOptions.Option captured = option;
                _btnMuteFor.DropDownItems.Add(new ToolStripMenuItem(captured.Label, null,
                    delegate { MuteFor(captured); }));
            }
            _btnUnmute = new ToolStripButton("Unmute now", null, delegate { Unmute(); });
            _btnUnmute.Visible = false;

            _status.Items.AddRange(new ToolStripItem[] {
                _stState, _stLines, _stResets, _stEvents, _stCensus, _stMute, _btnUnmute, _btnMuteFor });

            Controls.Add(split);
            Controls.Add(top);
            Controls.Add(_status);

            ResumeLayout(true);

            // Wiring
            _rbPoe1.CheckedChanged += (s, e) => OnGameChanged();
            _rbPoe2.CheckedChanged += (s, e) => OnGameChanged();
            _btnBrowse.Click += (s, e) => BrowseLogFile();
            _btnBrowseFolder.Click += (s, e) => BrowseLogFolder();
            _btnDetect.Click += (s, e) => DetectLogFile();
            _btnStartStop.Click += (s, e) => ToggleWatching();

            _btnAdd.Click += (s, e) => AddRule();
            _btnEdit.Click += (s, e) => EditSelected();
            _btnDuplicate.Click += (s, e) => DuplicateRule();
            _btnDelete.Click += (s, e) => DeleteRule();
            _btnTest.Click += (s, e) => TestSound();
            _btnUp.Click += (s, e) => MoveRule(-1);
            _btnDown.Click += (s, e) => MoveRule(1);

            _lvRules.SelectedIndexChanged += (s, e) => SelectRule(_lvRules.SelectedIndices.Count > 0 ? _lvRules.SelectedIndices[0] : -1);
            _lvRules.DoubleClick += (s, e) => EditSelected();
            _lvRules.ItemChecked += (s, e) => OnRuleChecked();

            _btnApply.Click += (s, e) => ApplyEditor();
            _chkMatchAll.CheckedChanged += (s, e) => _txtKeywords.Enabled = !_chkMatchAll.Checked;
            _btnBrowseSound.Click += (s, e) => BrowseSoundFile();
            _btnBrowseSoundFolder.Click += (s, e) => BrowseSoundFolder();
            _btnClearSound.Click += (s, e) => { _txtSoundPath.Text = ""; };

            _numMasterVolume.ValueChanged += (s, e) => OnSettingsChanged();
            _numGlobalCooldown.ValueChanged += (s, e) => OnSettingsChanged();
            _numPollMs.ValueChanged += (s, e) => OnSettingsChanged();
            _chkStartOnLaunch.CheckedChanged += (s, e) => OnSettingsChanged();
            _chkMinimizeToTray.CheckedChanged += (s, e) => OnSettingsChanged();
            _chkDebugLog.CheckedChanged += (s, e) =>
            {
                Log.Verbose = _chkDebugLog.Checked;
                OnSettingsChanged();
            };

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { Hide(); e.Handled = true; }
            };
        }

        /// <summary>
        /// A button that is exactly as wide as its own text needs. Plain AutoSize together with a
        /// shared FlowLayoutPanel made a wider label ("Browse folder") share the narrower one's size
        /// and clip, so the width is measured here with TextRenderer.
        /// </summary>
        private Button MakeTextButton(string text)
        {
            var b = new Button { Text = text, AutoSize = false, AutoSizeMode = AutoSizeMode.GrowOnly };
            Size preferred = TextRenderer.MeasureText(text, b.Font);
            b.Width = preferred.Width + 22;   // padding + focus rectangle
            b.Height = 25;
            b.Margin = new Padding(3, 3, 3, 3);
            return b;
        }
        private void BuildRulesPane(Control host)
        {
            var pane = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(8, 4, 8, 4) };
            pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));

            // --- left: rules list ---
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblRules = new Label { Text = "Rules", Dock = DockStyle.Top, AutoSize = true, Font = new Font(Font, FontStyle.Bold) };

            _lvRules = new ListView();
            _lvRules.Dock = DockStyle.Fill;
            _lvRules.View = View.Details;
            _lvRules.CheckBoxes = true;
            _lvRules.FullRowSelect = true;
            _lvRules.HideSelection = false;
            _lvRules.MultiSelect = false;
            _lvRules.GridLines = false;
            _lvRules.ShowItemToolTips = true;
            _lvRules.Columns.Add("Rule", 150);
            _lvRules.Columns.Add("Summary", 260);
            _lvRules.Columns.Add("Vol", 50, HorizontalAlignment.Right);
            // §10.2 requires clicking ANYWHERE on a row to select it; FullRowSelect covers that.
            _lvRules.AllowDrop = true;
            _lvRules.ItemDrag += (s, e) =>
            {
                if (_lvRules.SelectedIndices.Count > 0)
                    _lvRules.DoDragDrop(_lvRules.SelectedIndices[0].ToString(), DragDropEffects.Move);
            };
            _lvRules.DragOver += (s, e) => e.Effect = DragDropEffects.Move;
            _lvRules.DragDrop += (s, e) =>
            {
                var pt = _lvRules.PointToClient(new Point(e.X, e.Y));
                var item = _lvRules.GetItemAt(pt.X, pt.Y);
                int target = item == null ? _core.Config.Rules.Count - 1 : item.Index;
                int from;
                if (int.TryParse((string)e.Data.GetData(typeof(string)), out from)) MoveRuleTo(from, target);
            };

            // Wrap rather than clip: seven buttons do not fit the 46%-wide pane, and the old
            // WrapContents=false + Dock=Fill combination silently hid "Down" beyond the edge.
            var btnRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Margin = new Padding(0, 4, 0, 0)
            };
            _btnAdd = new Button { Text = "Add", AutoSize = true };
            _btnEdit = new Button { Text = "Edit", AutoSize = true };
            _btnDuplicate = new Button { Text = "Duplicate", AutoSize = true };
            _btnDelete = new Button { Text = "Delete", AutoSize = true };
            _btnTest = new Button { Text = "Test", AutoSize = true };
            _btnUp = new Button { Text = "Up", AutoSize = true, Margin = new Padding(10, 3, 3, 3) };
            _btnDown = new Button { Text = "Down", AutoSize = true };
            btnRow.Controls.AddRange(new Control[] { _btnAdd, _btnEdit, _btnDuplicate, _btnDelete, _btnTest, _btnUp, _btnDown });

            var leftInner = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
            leftInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            leftInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftInner.Controls.Add(lblRules, 0, 0);
            leftInner.Controls.Add(_lvRules, 0, 1);
            leftInner.Controls.Add(btnRow, 0, 2);
            left.Controls.Add(leftInner, 0, 0);

            // --- right: editor ---
            _lblNoSelection = new Label
            {
                Text = "No rule selected.\n\nSelect a rule on the left to edit it,\nor press Add to create one.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = SystemColors.GrayText
            };

            _pnlEditor = new Panel { Dock = DockStyle.Fill, Visible = false, AutoScroll = true };

            var ed = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(4) };
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            int row = 0;
            AddField(ed, row++, "Name", out _txtName);
            AddField(ed, row++, "Keywords", out _txtKeywords);
            var lblKwHint = new Label { Text = "comma-separated · whole words · * = everything", AutoSize = true, ForeColor = SystemColors.GrayText };
            ed.Controls.Add(lblKwHint, 1, row++);
            ed.SetColumnSpan(lblKwHint, 2);

            ed.Controls.Add(new Label { Text = "Channel", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 6, 8, 6) }, 0, row);
            _cboChannel = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left, Width = 160 };
            _cboChannel.Items.AddRange(new object[] { "any", "guild", "party", "whisper", "trade", "global", "local", "system", "other" });
            ed.Controls.Add(_cboChannel, 1, row++);

            ed.Controls.Add(new Label { Text = "", AutoSize = true }, 0, row);
            _chkMatchAll = new CheckBox { Text = "Match all messages in this channel (ignore keywords)", AutoSize = true };
            ed.Controls.Add(_chkMatchAll, 1, row++);
            ed.SetColumnSpan(_chkMatchAll, 2);

            AddField(ed, row++, "From player", out _txtFromPlayer);
            var lblFromHint = new Label { Text = "blank = anyone · comma-separated · * wildcard, e.g. Ben*", AutoSize = true, ForeColor = SystemColors.GrayText };
            ed.Controls.Add(lblFromHint, 1, row++);
            ed.SetColumnSpan(lblFromHint, 2);

            ed.Controls.Add(new Label { Text = "Sound", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 6, 8, 6) }, 0, row);
            // Three buttons plus the path box do not fit one line in the editor pane, and the
            // ellipsis character renders as a stray underscore in the default UI font, so the
            // labels stay plain ASCII.
            var soundRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(0)
            };
            _txtSoundPath = new TextBox { Width = 330, Margin = new Padding(3, 4, 3, 4) };
            _btnBrowseSound = MakeTextButton("Browse file");
            _btnBrowseSoundFolder = MakeTextButton("Browse folder");
            _btnClearSound = MakeTextButton("Use default");
            soundRow.Controls.Add(_txtSoundPath);
            soundRow.Controls.Add(_btnBrowseSound);
            soundRow.Controls.Add(_btnBrowseSoundFolder);
            soundRow.Controls.Add(_btnClearSound);
            var soundTip = new ToolTip();
            soundTip.SetToolTip(_btnBrowseSound, "Open the Windows file picker to choose a .wav or .mp3");
            soundTip.SetToolTip(_btnBrowseSoundFolder, "Choose a folder of sounds; the first .wav/.mp3 in it is used");
            ed.Controls.Add(soundRow, 1, row++);
            ed.SetColumnSpan(soundRow, 2);
            var lblSoundHint = new Label { Text = "blank = bundled default sound", AutoSize = true, ForeColor = SystemColors.GrayText };
            ed.Controls.Add(lblSoundHint, 1, row++);
            ed.SetColumnSpan(lblSoundHint, 2);

            ed.Controls.Add(new Label { Text = "Volume", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 6, 8, 6) }, 0, row);
            _numRuleVolume = new NumericUpDown { Minimum = 0, Maximum = 100, Width = 80, Anchor = AnchorStyles.Left };
            ed.Controls.Add(_numRuleVolume, 1, row++);

            ed.Controls.Add(new Label { Text = "Cooldown (ms)", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 6, 8, 6) }, 0, row);
            _numCooldown = new NumericUpDown { Minimum = 0, Maximum = 600000, Increment = 100, Width = 100, Anchor = AnchorStyles.Left };
            ed.Controls.Add(_numCooldown, 1, row++);

            ed.Controls.Add(new Label { Text = "", AutoSize = true }, 0, row);
            _chkEnabled = new CheckBox { Text = "Enabled", AutoSize = true };
            ed.Controls.Add(_chkEnabled, 1, row++);

            _pnlEditor.Controls.Add(ed);

            // Apply is a primary action, so it is pinned to the bottom of the editor pane rather
            // than being the last row that can scroll out of view in a short pane.
            var applyBar = new Panel { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(4, 2, 4, 4) };
            _btnApply = new Button { Text = "Apply", AutoSize = true, Padding = new Padding(10, 2, 10, 2), Dock = DockStyle.Left };
            applyBar.Controls.Add(_btnApply);
            _pnlEditor.Controls.Add(applyBar);

            // The scrollable form must not run underneath the pinned bar.
            ed.Dock = DockStyle.Fill;
            ed.AutoScroll = true;
            _pnlEditor.AutoScroll = false;

            var rightHolder = new Panel { Dock = DockStyle.Fill };
            rightHolder.Controls.Add(_lblNoSelection);
            rightHolder.Controls.Add(_pnlEditor);

            pane.Controls.Add(left, 0, 0);
            pane.Controls.Add(rightHolder, 1, 0);
            host.Controls.Add(pane);
        }

        private static void AddField(TableLayoutPanel t, int row, string label, out TextBox box)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(4, 6, 8, 6) }, 0, row);
            box = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 4, 4, 4) };
            t.Controls.Add(box, 1, row);
            t.SetColumnSpan(box, 2);
        }

        private void BuildEventPane(Control host)
        {
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Padding = new Padding(8, 4, 8, 4) };
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var header = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            header.Controls.Add(new Label { Text = "Match log", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 6, 12, 0) });

            var btnClearLog = new Button { Text = "Clear", AutoSize = true };
            btnClearLog.Click += (s, e) => { _core.ClearEvents(); RefreshEvents(); };
            header.Controls.Add(btnClearLog);

            var btnResetCensus = new Button { Text = "Reset counts", AutoSize = true };
            btnResetCensus.Click += (s, e) =>
            {
                var n = _core.Notifier;
                if (n != null) n.ResetCensus();
            };
            header.Controls.Add(btnResetCensus);

            p.Controls.Add(header, 0, 0);

            _lvEvents = new ListView();
            _lvEvents.Dock = DockStyle.Fill;
            _lvEvents.View = View.Details;
            _lvEvents.FullRowSelect = true;
            _lvEvents.GridLines = false;
            _lvEvents.MultiSelect = true;
            _lvEvents.HideSelection = true;
            _lvEvents.Columns.Add("Time", 70);
            _lvEvents.Columns.Add("Channel", 65);
            _lvEvents.Columns.Add("Player", 130);
            _lvEvents.Columns.Add("Message", 420);
            _lvEvents.Columns.Add("Rule", 120);
            _lvEvents.Columns.Add("State", 75);
            // Keep the message column absorbing the window's spare width.
            _lvEvents.Resize += delegate
            {
                int other = 70 + 65 + 130 + 120 + 75;
                int target = Math.Max(200, _lvEvents.ClientSize.Width - other - 4);
                if (_lvEvents.Columns[3].Width != target) _lvEvents.Columns[3].Width = target;
            };
            p.Controls.Add(_lvEvents, 0, 1);

            host.Controls.Add(p);
        }

        // ======================================================================
        //  Data binding
        // ======================================================================

        private void BindConfig()
        {
            _loading = true;
            var c = _core.Config;

            _rbPoe2.Checked = c.Game == "poe2";
            _rbPoe1.Checked = c.Game != "poe2";
            _txtLogPath.Text = c.ActiveLogPath();

            _numPollMs.Value = AppConfig.Clamp(c.PollMs, 50, 2000);
            _numMasterVolume.Value = AppConfig.Clamp(c.MasterVolume, 0, 100);
            _numGlobalCooldown.Value = AppConfig.Clamp((int)c.GlobalCooldownMs, 0, 60000);
            _chkStartOnLaunch.Checked = c.StartWatchingOnLaunch;
            _chkMinimizeToTray.Checked = c.MinimizeToTray;
            _chkDebugLog.Checked = c.DebugLog;
            _txtConfigPath.Text = c.ConfigPath;
            _txtCharacterNames.Text = c.CharacterNames;
            Log.Verbose = c.DebugLog;

            UpdateStartStopButton();
            _loading = false;
        }

        private void RefreshRuleList()
        {
            int keep = _editingIndex;
            _loading = true;
            _lvRules.BeginUpdate();
            _lvRules.Items.Clear();
            var rules = _core.Config.Rules;
            for (int i = 0; i < rules.Count; i++)
            {
                var r = rules[i];
                var it = new ListViewItem(r.Name);
                it.SubItems.Add(r.Summary());
                it.SubItems.Add(r.Volume + "%");
                it.Checked = r.Enabled;
                it.Tag = i;
                if (!r.Enabled) it.ForeColor = SystemColors.GrayText;   // §10.2: dim disabled rules
                _lvRules.Items.Add(it);
            }
            _lvRules.EndUpdate();
            _loading = false;

            if (keep >= 0 && keep < _lvRules.Items.Count)
            {
                _lvRules.Items[keep].Selected = true;
                _lvRules.Items[keep].Focused = true;
            }
        }

        private void SelectRule(int index)
        {
            _editingIndex = index;

            if (index < 0 || index >= _core.Config.Rules.Count)
            {
                // §10.2: the editor is hidden when unused, not left showing stale values.
                _lblNoSelection.Visible = true;
                _pnlEditor.Visible = false;
                _btnEdit.Enabled = _btnDuplicate.Enabled = _btnDelete.Enabled = false;
                _btnTest.Enabled = _btnUp.Enabled = _btnDown.Enabled = false;
                return;
            }

            _btnEdit.Enabled = _btnDuplicate.Enabled = _btnDelete.Enabled = true;
            _btnTest.Enabled = _btnUp.Enabled = _btnDown.Enabled = true;

            // §10.2: selecting a rule OPENS it in the editor. Without this the right pane still says
            // "No rule selected" and selection looks broken.
            LoadEditor(_core.Config.Rules[index]);
            _lblNoSelection.Visible = false;
            _pnlEditor.Visible = true;
        }

        private void LoadEditor(Rule r)
        {
            _loading = true;
            _txtName.Text = r.Name;
            _txtKeywords.Text = r.Keywords;
            _chkMatchAll.Checked = r.MatchAll;
            _txtKeywords.Enabled = !r.MatchAll;
            _txtFromPlayer.Text = r.FromPlayer;
            _txtSoundPath.Text = r.SoundPath;
            _numRuleVolume.Value = AppConfig.Clamp(r.Volume, 0, 100);
            _numCooldown.Value = AppConfig.Clamp((int)r.CooldownMs, 0, 600000);
            _chkEnabled.Checked = r.Enabled;
            int idx = _cboChannel.Items.IndexOf(Rule.ChannelToString(r.Channel));
            _cboChannel.SelectedIndex = idx >= 0 ? idx : 1;
            _loading = false;
        }

        // ======================================================================
        //  Rule operations
        // ======================================================================

        private void AddRule()
        {
            // A new rule starts from the same match-all guild default as the seed rule: it is
            // immediately valid (keywords are not required in match-all mode) and does something
            // useful before the user edits it.
            var r = Rule.Seed();
            r.Name = "New rule";

            _core.Config.Rules.Add(r);
            SaveAndRebuild();
            _editingIndex = _core.Config.Rules.Count - 1;
            RefreshRuleList();
            SelectRule(_core.Config.Rules.Count - 1);
            _txtName.Focus();
            _txtName.SelectAll();
        }

        private void EditSelected()
        {
            if (_editingIndex >= 0) { SelectRule(_editingIndex); _txtName.Focus(); }
        }

        private void DuplicateRule()
        {
            if (_editingIndex < 0) return;
            var src = _core.Config.Rules[_editingIndex];
            var copy = src.Clone();
            copy.Name = src.Name + " (copy)";   // §10.3
            _core.Config.Rules.Insert(_editingIndex + 1, copy);
            SaveAndRebuild();
            int i = _editingIndex + 1;
            RefreshRuleList();
            SelectRule(i);
        }

        private void DeleteRule()
        {
            if (_editingIndex < 0) return;
            _core.Config.Rules.RemoveAt(_editingIndex);
            // §10.3: deleting the last rule re-creates the seed rule.
            if (_core.Config.Rules.Count == 0) _core.Config.Rules.Add(Rule.Seed());
            SaveAndRebuild();
            int next = Math.Min(_editingIndex, _core.Config.Rules.Count - 1);
            RefreshRuleList();
            SelectRule(next);
        }

        private void MoveRule(int delta)
        {
            if (_editingIndex < 0) return;
            int to = _editingIndex + delta;
            if (to < 0 || to >= _core.Config.Rules.Count) return;
            MoveRuleTo(_editingIndex, to);
        }

        private void MoveRuleTo(int from, int to)
        {
            if (from < 0 || from >= _core.Config.Rules.Count) return;
            if (to < 0) to = 0;
            if (to >= _core.Config.Rules.Count) to = _core.Config.Rules.Count - 1;
            if (from == to) return;

            var r = _core.Config.Rules[from];
            _core.Config.Rules.RemoveAt(from);
            _core.Config.Rules.Insert(to, r);
            SaveAndRebuild();
            RefreshRuleList();
            SelectRule(to);
        }

        private void TestSound()
        {
            if (_editingIndex < 0) return;
            var r = EditorRule(false);
            _core.PlayPreview(r.SoundPath, r.Volume);
        }

        private void OnRuleChecked()
        {
            if (_loading) return;
            // Sync checkbox state back into the model.
            for (int i = 0; i < _lvRules.Items.Count && i < _core.Config.Rules.Count; i++)
            {
                var r = _core.Config.Rules[i];
                r.Enabled = _lvRules.Items[i].Checked;
                _lvRules.Items[i].ForeColor = r.Enabled ? SystemColors.ControlText : SystemColors.GrayText;
            }
            SaveAndRebuild();
        }

        /// <summary>Read the editor into a Rule without committing it.</summary>
        private Rule EditorRule(bool useExistingIfInvalid)
        {
            var r = _editingIndex >= 0 && _editingIndex < _core.Config.Rules.Count
                ? _core.Config.Rules[_editingIndex].Clone()
                : new Rule();

            r.Name = _txtName.Text.Trim();
            r.Keywords = _txtKeywords.Text.Trim();
            r.MatchAll = _chkMatchAll.Checked;
            r.FromPlayer = _txtFromPlayer.Text.Trim();
            r.SoundPath = _txtSoundPath.Text.Trim();
            r.Volume = (int)_numRuleVolume.Value;
            r.CooldownMs = (long)_numCooldown.Value;
            r.Enabled = _chkEnabled.Checked;

            Channel c;
            r.Channel = Rule.TryParseChannel(_cboChannel.SelectedItem as string, out c) ? c : Channel.Guild;
            return r;
        }

        private void ApplyEditor()
        {
            if (_editingIndex < 0 || _editingIndex >= _core.Config.Rules.Count) return;

            var r = EditorRule(true);

            if (r.Name.Length == 0)
            {
                MessageBox.Show(this, "Give the rule a name.", "PoE Chat Notifier", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _txtName.Focus();
                return;
            }

            // §10.2: keywords are required UNLESS the rule matches all messages.
            if (!r.MatchAll && r.Keywords.Length == 0)
            {
                MessageBox.Show(this,
                    "This rule needs keywords, or tick \"Match all messages in this channel\".",
                    "PoE Chat Notifier", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _txtKeywords.Focus();
                return;
            }

            string warn = SoundPaths.ValidateForSave(r.SoundPath);
            if (warn != null)
            {
                // §8.3: warn at save time rather than failing silently at play time.
                MessageBox.Show(this, warn, "Sound file", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            _core.Config.Rules[_editingIndex] = r;
            SaveAndRebuild();
            RefreshRuleList();
            SelectRule(_editingIndex);
        }

        // ======================================================================
        //  Top bar operations
        // ======================================================================

        private void OnGameChanged()
        {
            if (_loading) return;
            _core.Config.Game = _rbPoe2.Checked ? "poe2" : "poe1";
            _loading = true;
            _txtLogPath.Text = _core.Config.ActiveLogPath();
            _loading = false;
            SaveAndRebuild();

            if (_core.Running) _core.Restart();
            UpdateStartStopButton();
        }

        private void BrowseLogFile()
        {
            // Opens the real Windows (Explorer) open-file dialog, starting where the log most likely
            // is. build.md §11.5's crash does not reproduce in this build; see FileDialogs.
            var r = FileDialogs.Show(
                this,
                FileDialogs.Kind.File,
                "Choose the Path of Exile log file (Client.txt)",
                FileDialogs.SuggestedLogStart(CurrentLogPath(), _core.Config.Game),
                new[] { "*.txt" },
                null);

            if (r.Error != null)
            {
                MessageBox.Show(this, "Could not open the file browser:\n" + r.Error, "PoE Chat Notifier",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (r.Accepted && !string.IsNullOrEmpty(r.Path)) SetLogPath(r.Path);
        }

        private void BrowseLogFolder()
        {
            // Lets the user point at the "logs" folder itself; we then use Client.txt inside it.
            var r = FileDialogs.Show(
                this,
                FileDialogs.Kind.Folder,
                "Choose the Path of Exile 'logs' folder",
                FileDialogs.SuggestedLogStart(CurrentLogPath(), _core.Config.Game),
                null,
                "Client.txt");

            if (r.Error != null)
            {
                MessageBox.Show(this, "Could not open the folder browser:\n" + r.Error, "PoE Chat Notifier",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!r.Accepted || string.IsNullOrEmpty(r.Path)) return;

            if (Directory.Exists(r.Path))
            {
                // A bare folder was chosen and it has no Client.txt.
                MessageBox.Show(this,
                    "That folder does not contain Client.txt:\n\n" + r.Path +
                    "\n\nChoose the folder that has the game's Client.txt (usually the 'logs' folder), " +
                    "or use Browse file to pick the file itself.",
                    "PoE Chat Notifier", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetLogPath(r.Path);
        }

        private string CurrentLogPath()
        {
            string typed = _txtLogPath.Text.Trim();
            return typed.Length > 0 ? typed : _core.Config.ActiveLogPath();
        }

        private IEnumerable<string> LogFileSuggestions()
        {
            var list = new List<string>();
            foreach (string c in GamePaths.CandidatesFor(_core.Config.Game))
                if (File.Exists(c)) list.Add(c);
            // Any Client.txt beside the exe (e.g. a staged/copied install).
            try
            {
                string local = Path.Combine(SoundPaths.ExeDirectory, "Client.txt");
                if (File.Exists(local)) list.Add(local);
            }
            catch { }
            return list;
        }

        private void DetectLogFile()
        {
            string found = GamePaths.Detect(_core.Config.Game);
            if (found == null)
            {
                MessageBox.Show(this,
                    "No Path of Exile log was found in the standard locations.\n\n" +
                    "Expected something like:\n" +
                    @"  C:\Program Files (x86)\Grinding Gear Games\Path of Exile\logs\Client.txt\n\n" +
                    "Use Browse to point at your Client.txt.",
                    "Detect log", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetLogPath(found);
        }

        private void SetLogPath(string path)
        {
            _loading = true;
            _txtLogPath.Text = path;
            _core.Config.SetActiveLogPath(path);
            _loading = false;
            SaveAndRebuild();

            if (_core.Running) _core.Restart();
        }

        private void ToggleWatching()
        {
            if (_core.Running)
            {
                _core.Stop();
            }
            else
            {
                _core.Config.SetActiveLogPath(_txtLogPath.Text.Trim());
                SaveAndRebuild();
                if (!_core.Start())
                {
                    MessageBox.Show(this, _core.StatusText, "Cannot start watching",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            UpdateStartStopButton();
            RefreshLive();
        }

        public void UpdateStartStopButton()
        {
            _btnStartStop.Text = _core.Running ? "Stop" : "Start";
        }

        private void OnSettingsChanged()
        {
            if (_loading) return;
            var c = _core.Config;
            c.MasterVolume = (int)_numMasterVolume.Value;
            c.GlobalCooldownMs = (long)_numGlobalCooldown.Value;
            c.PollMs = (int)_numPollMs.Value;
            c.StartWatchingOnLaunch = _chkStartOnLaunch.Checked;
            c.MinimizeToTray = _chkMinimizeToTray.Checked;
            c.DebugLog = _chkDebugLog.Checked;
            c.CharacterNames = _txtCharacterNames.Text.Trim();
            SaveAndRebuild();
        }

        private void SaveAndRebuild()
        {
            string err = _core.Config.Save();
            if (err != null) Log.Error("config save failed: " + err, null);
            _core.RebuildNotifier();
        }

        // ======================================================================
        //  Live refresh
        // ======================================================================

        private void RefreshLive()
        {
            _stState.Text = _core.Running ? (_core.StatusText ?? "Watching") : "Stopped";
            _stLines.Text = "lines " + _core.LinesRead;
            _stResets.Text = "resets " + _core.ResetCount;
            _stEvents.Text = "events " + _core.EventCount;

            var n = _core.Notifier;
            if (n != null)
            {
                // §13.1: the census is how a user confirms guild chat is actually in their log.
                var sb = new StringBuilder();
                var census = n.ChannelCensus;
                for (int i = 0; i < census.Length; i++)
                {
                    if (census[i] == 0) continue;
                    if (sb.Length > 0) sb.Append("  ");
                    sb.Append(((Channel)i).ToString().ToLowerInvariant()).Append('=').Append(census[i]);
                }
                _stCensus.Text = sb.Length == 0 ? "" : sb.ToString();
            }

            bool muted = n != null && n.IsMuted;
            _stMute.Text = muted ? MuteOptions.DescribeRemaining(n.MuteUntilUnix).ToUpperInvariant() : "";
            _stMute.ForeColor = muted ? Color.DarkOrange : SystemColors.ControlText;
            _btnUnmute.Visible = muted;

            _btnStartStop.Text = _core.Running ? "Stop" : "Start";

            RefreshEvents();
        }

        /// <summary>Force an immediate refresh (used when the window is shown from the tray).</summary>
        public void SyncNow()
        {
            try
            {
                UpdateStartStopButton();
                RefreshRuleList();
                if (_editingIndex >= _core.Config.Rules.Count) _editingIndex = _core.Config.Rules.Count - 1;
                RefreshLive();
            }
            catch (Exception ex)
            {
                Log.Error("sync failed", ex);
            }
        }

        private static DateTime FromUnix(long unix)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).ToLocalTime().AddSeconds(unix);
        }

        /// <summary>
        /// The match-log rows currently displayed, newest first. Exposed so the behaviour can be
        /// verified end to end against a real window rather than only through unit tests.
        /// </summary>
        public string[] MatchLogRows()
        {
            var rows = new List<string>();
            foreach (ListViewItem item in _lvEvents.Items) rows.Add(item.Text + " | " + item.SubItems[2].Text + " | " + item.SubItems[3].Text);
            return rows.ToArray();
        }

        private void RefreshEvents()
        {
            var events = _core.SnapshotEvents();

            // Cheap identity check: rebuild only when the newest event changed.
            if (_lvEvents.Items.Count > 0 && events.Count > 0)
            {
                var top = _lvEvents.Items[0];
                if (top.Tag is MatchEvent && ReferenceEquals(top.Tag, events[0]) && _lvEvents.Items.Count == events.Count)
                    return;
            }
            else if (_lvEvents.Items.Count == 0 && events.Count == 0)
            {
                return;
            }

            _lvEvents.BeginUpdate();
            _lvEvents.Items.Clear();
            int show = Math.Min(events.Count, 120);
            for (int i = 0; i < show; i++)
            {
                var e = events[i];
                var it = new ListViewItem(e.Clock);
                it.SubItems.Add(e.Channel.ToString().ToLowerInvariant());
                it.SubItems.Add(e.Name);
                it.SubItems.Add(e.Message);
                it.SubItems.Add(e.FiredRule ?? e.MatchedRulesText());
                it.SubItems.Add(StateText(e.State));
                it.Tag = e;

                // §13: three visually distinct states.
                switch (e.State)
                {
                    case EventState.Fired: it.ForeColor = Color.FromArgb(0, 120, 0); break;      // green
                    case EventState.Muted: it.ForeColor = Color.FromArgb(180, 110, 0); break;    // amber
                    case EventState.Suppressed: it.ForeColor = SystemColors.GrayText; break;     // grey
                }
                _lvEvents.Items.Add(it);
            }
            _lvEvents.EndUpdate();
        }

        private static string StateText(EventState s)
        {
            switch (s)
            {
                case EventState.Fired: return "played";
                case EventState.Muted: return "muted";
                default: return "cooldown";
            }
        }

        // ======================================================================
        //  Misc
        // ======================================================================

        private void BrowseSoundFile()
        {
            // The real Windows open-file dialog, starting beside the exe / in sounds\.
            var r = FileDialogs.Show(
                this,
                FileDialogs.Kind.SoundFile,
                "Choose a sound for this rule",
                FileDialogs.SuggestedSoundStart(_txtSoundPath.Text.Trim()),
                null,
                null);

            if (r.Error != null)
            {
                MessageBox.Show(this, "Could not open the file browser:\n" + r.Error, "PoE Chat Notifier",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (r.Accepted && !string.IsNullOrEmpty(r.Path)) _txtSoundPath.Text = r.Path;
        }

        private void BrowseSoundFolder()
        {
            // Point at a folder of sounds; the first playable audio file in it is used.
            var r = FileDialogs.Show(
                this,
                FileDialogs.Kind.Folder,
                "Choose a folder of sounds (.wav / .mp3)",
                FileDialogs.SuggestedSoundStart(_txtSoundPath.Text.Trim()),
                null,
                null);

            if (r.Error != null)
            {
                MessageBox.Show(this, "Could not open the folder browser:\n" + r.Error, "PoE Chat Notifier",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!r.Accepted || string.IsNullOrEmpty(r.Path) || !Directory.Exists(r.Path)) return;

            string[] found;
            try { found = Directory.GetFiles(r.Path, "*.wav"); }
            catch { found = new string[0]; }
            if (found.Length == 0)
            {
                try { found = Directory.GetFiles(r.Path, "*.mp3"); }
                catch { found = new string[0]; }
            }

            if (found.Length == 0)
            {
                MessageBox.Show(this, "That folder has no .wav or .mp3 files:\n\n" + r.Path,
                    "PoE Chat Notifier", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Array.Sort(found, StringComparer.OrdinalIgnoreCase);
            _txtSoundPath.Text = found[0];
        }
        private void MuteFor(MuteOptions.Option option)
        {
            _core.SetMute(MuteOptions.DeadlineFor(option.Duration));
            _core.Config.Save();
            Log.Info("muted for " + option.Label);
            RefreshLive();
            if (MuteChanged != null) MuteChanged(this, EventArgs.Empty);
        }

        private void Unmute()
        {
            _core.SetMute(0);
            _core.Config.Save();
            Log.Info("unmuted");
            RefreshLive();
            if (MuteChanged != null) MuteChanged(this, EventArgs.Empty);
        }

        /// <summary>Raised so the tray menu can mirror a mute set from the window.</summary>
        public event EventHandler MuteChanged;

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                // The app lives in the tray: closing the window hides it rather than exiting.
                e.Cancel = true;
                Native.HideWindow(this);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _uiTimer.Stop();
            _uiTimer.Dispose();
            base.OnFormClosed(e);
        }
    }
}
