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
        private Button _btnDetect;
        private Button _btnStartStop;

        // Advanced (collapsed)
        private Panel _grpAdvanced;
        private SplitContainer _split;
        private NumericUpDown _numPollMs;
        private CheckBox _chkStartOnLaunch;
        private CheckBox _chkDebugLog;
        private TextBox _txtConfigPath;
        private TextBox _txtCharacterNames;
        private ComboBox _cboTheme;

        /// <summary>Raised when the user picks a different theme; the host rebuilds the window.</summary>
        public event EventHandler ThemeChanged;
        private NumericUpDown _numMasterVolume;
        private NumericUpDown _numGlobalCooldown;

        // Left: rule list
        private ListView _lvRules;
        private Button _btnAdd;
        private Button _btnDuplicate;
        private Button _btnDelete;
        private Button _btnTest;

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

            // The palette must be chosen BEFORE any control is created: factories such as
            // UiTheme.Card and StyleButton read UiTheme.Current when they run. Changing the theme
            // therefore rebuilds the window (see Program.ApplyTheme), rather than recolouring.
            UiTheme.Use(core == null || core.Config == null ? null : core.Config.Theme);

            Text = "PoE Chat Notifier";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(920, 620);
            Size = new Size(1080, 760);
            KeyPreview = true;
            ShowInTaskbar = true;   // only visible while the window is shown; hidden = no taskbar slot
            StartPosition = FormStartPosition.CenterScreen;
            UiTheme.ApplyWindow(this);
            DoubleBuffered = true;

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
            top.Padding = new Padding(12, 10, 12, 6);
            top.BackColor = UiTheme.Current.Window;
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

            var lblSource = UiTheme.FieldLabel("Log source:");

            _rbPoe1 = new RadioButton { Text = "PoE 1", AutoSize = true, Checked = true };
            _rbPoe2 = new RadioButton { Text = "PoE 2", AutoSize = true };
            var flpRadio = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            flpRadio.Controls.Add(_rbPoe1);
            flpRadio.Controls.Add(_rbPoe2);

            _txtLogPath = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 4, 4) };
            // One picker: "Browse folder" and "Browse file" both opened the same Explorer dialog and
            // the user can navigate to any folder from within it, so having two was redundant.
            _btnBrowse = MakeTextButton("Browse");
            _btnDetect = MakeTextButton("Detect");
            _btnStartStop = MakeTextButton("Start", true);
            var tip = new ToolTip();
            tip.SetToolTip(_btnBrowse, "Open the Windows file picker to choose Client.txt");
            tip.SetToolTip(_btnDetect, "Search the standard install locations for Client.txt");

            top.Controls.Add(lblSource, 0, 0);
            top.Controls.Add(flpRadio, 1, 0);
            top.Controls.Add(_txtLogPath, 2, 0);
            top.Controls.Add(_btnBrowse, 3, 0);
            top.Controls.Add(_btnDetect, 4, 0);
            top.Controls.Add(_btnStartStop, 5, 0);
            top.SetColumnSpan(_btnStartStop, 2);



            // Advanced group, collapsed by default.
            //
            // Sizing note: this lives in a Dock=Top/AutoSize TableLayoutPanel, so it must report a
            // real preferred height. A GroupBox never does that reliably, and Dock=Fill inside an
            // AutoSize row resolves to whatever height is left — which is why the bottom row used
            // to be clipped. The group is therefore Dock=Top + AutoSize, sized by its inner table
            // (grown to its children, with a lowest row that takes up the slack), and floored by an
            // explicit MinimumSize so it can never collapse below the controls it holds.
            // A GroupBox caption is painted by Windows in the system colour and ignores ForeColor,
            // which made "Advanced" unreadable in the dark themes. Use a plain Panel plus a themed
            // label instead, so the heading follows the palette like everything else.
            _grpAdvanced = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Visible = false,
                Padding = new Padding(10, 4, 10, 8),
                Margin = new Padding(0, 2, 0, 2),
                BackColor = UiTheme.Current.Surface,
                ForeColor = UiTheme.Current.TextPrimary
            };

            var adv = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 4,
                RowCount = 6,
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

            adv.Controls.Add(UiTheme.FieldLabel("Poll interval (ms):"), 0, 0);
            _numPollMs = new NumericUpDown { Minimum = 50, Maximum = 2000, Increment = 50, Width = 80, Anchor = AnchorStyles.Left };
            adv.Controls.Add(_numPollMs, 1, 0);
            adv.Controls.Add(UiTheme.FieldLabel("Master volume (%):"), 2, 0);
            _numMasterVolume = new NumericUpDown { Minimum = 0, Maximum = 100, Width = 80, Anchor = AnchorStyles.Left };
            adv.Controls.Add(_numMasterVolume, 3, 0);

            adv.Controls.Add(UiTheme.FieldLabel("Global cooldown (ms):"), 0, 1);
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
            _chkDebugLog = new CheckBox { Text = "Debug log", AutoSize = true, Margin = new Padding(0, 3, 18, 3) };
            chkFlow.Controls.Add(_chkStartOnLaunch);
            chkFlow.Controls.Add(_chkDebugLog);
            adv.Controls.Add(chkFlow, 0, 2);
            adv.SetColumnSpan(chkFlow, 4);

            adv.Controls.Add(UiTheme.FieldLabel("Config file:"), 0, 3);
            _txtConfigPath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Margin = new Padding(3, 4, 3, 4) };
            adv.Controls.Add(_txtConfigPath, 1, 3);
            // Column 1 is a fixed-width column (the spin boxes) and column 3 takes the remaining
            // width, so the path box has to span both to stay useful.
            adv.SetColumnSpan(_txtConfigPath, 3);

            // Own character name(s). Lines spoken by these are ignored completely, so a rule can
            // never notify you about your own messages.
            adv.Controls.Add(UiTheme.FieldLabel("My character(s):"), 0, 4);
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

            // Theme picker. Changing it rebuilds the window so every control picks up the palette.
            adv.RowCount = 6;
            adv.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            adv.Controls.Add(UiTheme.FieldLabel("Theme:"), 0, 5);
            _cboTheme = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Anchor = AnchorStyles.Left,
                Width = 200,
                Margin = new Padding(3, 4, 3, 4)
            };
            foreach (Palette pal in UiTheme.Palettes) _cboTheme.Items.Add(pal.DisplayName);
            adv.Controls.Add(_cboTheme, 1, 5);
            var themeHint = UiTheme.HintLabel("applies immediately; the window reopens");
            adv.Controls.Add(themeHint, 2, 5);
            adv.SetColumnSpan(themeHint, 2);
            _cboTheme.SelectedIndexChanged += delegate
            {
                if (_loading || _cboTheme.SelectedIndex < 0) return;
                string id = UiTheme.Ids()[_cboTheme.SelectedIndex];
                if (id == _core.Config.Theme) return;

                _core.Config.Theme = id;
                _core.Config.Save();
                Log.Info("theme changed to " + id);
                if (ThemeChanged != null) ThemeChanged(this, EventArgs.Empty);
            };

            _grpAdvanced.Controls.Add(adv);

            // The themed "Advanced" heading sits above the options, inside the same container.
            var advInner = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(0),
                BackColor = UiTheme.Current.Surface
            };
            advInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            advInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            advInner.Controls.Add(UiTheme.HeadingLabel("Advanced"), 0, 0);
            adv.Dock = DockStyle.Top;
            advInner.Controls.Add(adv, 0, 1);

            _grpAdvanced.Controls.Clear();
            _grpAdvanced.Controls.Add(advInner);
            top.Controls.Add(_grpAdvanced, 0, 2);
            top.SetColumnSpan(_grpAdvanced, 7);

            var lnkAdv = new LinkLabel { Text = "Show advanced options", AutoSize = true, Margin = new Padding(2, 2, 2, 4) };
            UiTheme.StyleLink(lnkAdv);
            lnkAdv.LinkClicked += (s, e) =>
            {
                _grpAdvanced.Visible = !_grpAdvanced.Visible;
                lnkAdv.Text = _grpAdvanced.Visible ? "Hide advanced options" : "Show advanced options";

                // Changing Visible on an AutoSize child does not always re-run the parent's layout,
                // which is what left the group clipped. Force the chain to re-measure.
                _grpAdvanced.PerformLayout();
                top.PerformLayout();
                ApplySplitSizing();
                PerformLayout();
                Refresh();
            };
            top.Controls.Add(lnkAdv, 0, 1);
            top.SetColumnSpan(lnkAdv, 2);

            // ---------------- main split ----------------
            var split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            split.SplitterDistance = 500;
            // Low minimums: the Advanced panel is tall, and generous minimums made the splitter
            // clamp far above the available height, clipping the bottom of the editor.
            split.Panel1MinSize = 180;
            split.Panel2MinSize = 90;
            _split = split;
            split.Resize += delegate { ApplySplitSizing(); };

            BuildRulesPane(split.Panel1);
            BuildEventPane(split.Panel2);

            // ---------------- status bar ----------------
            _status = new StatusStrip();
            _status.BackColor = UiTheme.Current.Surface;
            _status.SizingGrip = false;
            _status.Padding = new Padding(8, 0, 8, 0);

            _stState = new ToolStripStatusLabel("Stopped")
            {
                Font = UiTheme.Metric,
                ForeColor = UiTheme.Current.TextMuted,
                BorderSides = ToolStripStatusLabelBorderSides.Right,
                BorderStyle = Border3DStyle.Etched
            };
            _stLines = MetricLabel("lines 0");
            _stResets = MetricLabel("resets 0");
            _stEvents = MetricLabel("events 0");
            _stCensus = new ToolStripStatusLabel("")
            {
                Spring = true,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = UiTheme.Current.TextMuted,
                Font = UiTheme.Small
            };
            _stMute = new ToolStripStatusLabel("") { Font = UiTheme.Metric, ForeColor = SystemColors.ControlText };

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
            _btnUnmute = new ToolStripButton("Unmute", null, delegate { Unmute(); });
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
            _btnDetect.Click += (s, e) => DetectLogFile();
            _btnStartStop.Click += (s, e) => ToggleWatching();

            _btnAdd.Click += (s, e) => AddRule();
            _btnDuplicate.Click += (s, e) => DuplicateRule();
            _btnDelete.Click += (s, e) => DeleteRule();
            _btnTest.Click += (s, e) => TestSound();

            _lvRules.SelectedIndexChanged += (s, e) => { if (IsLoaded) SelectRule(_lvRules.SelectedIndices.Count > 0 ? _lvRules.SelectedIndices[0] : -1); };
            _lvRules.DoubleClick += (s, e) => { if (IsLoaded) EditSelected(); };
            _lvRules.ItemChecked += (s, e) => OnRuleChecked();

            _btnApply.Click += (s, e) => ApplyEditor();
            _chkMatchAll.CheckedChanged += (s, e) => _txtKeywords.Enabled = !_chkMatchAll.Checked;
            _btnBrowseSound.Click += (s, e) => BrowseSoundFile();
            _btnClearSound.Click += (s, e) => { _txtSoundPath.Text = ""; };

            _numMasterVolume.ValueChanged += (s, e) => OnSettingsChanged();
            _numGlobalCooldown.ValueChanged += (s, e) => OnSettingsChanged();
            _numPollMs.ValueChanged += (s, e) => OnSettingsChanged();
            _chkStartOnLaunch.CheckedChanged += (s, e) => OnSettingsChanged();
            HookCheckboxToggling();
            _chkDebugLog.CheckedChanged += (s, e) =>
            {
                Log.Verbose = _chkDebugLog.Checked;
                OnSettingsChanged();
            };

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { Hide(); e.Handled = true; }
            };

            StyleInputsAndToggles();
        }

        /// <summary>
        /// Apply the palette to every input and toggle. Text boxes are white by default, which turns
        /// into an unreadable block of glare in a dark theme, so they are explicitly coloured.
        /// </summary>
        private void StyleInputsAndToggles()
        {
            foreach (Control c in Descendants(this))
            {
                if (c is TextBox || c is NumericUpDown || c is ComboBox) UiTheme.StyleInput(c);
                else if (c is GroupBox) c.ForeColor = UiTheme.Current.TextPrimary;
                else if (c is CheckBox) UiTheme.StyleCheck((CheckBox)c);
                else if (c is RadioButton) UiTheme.StyleRadio((RadioButton)c);
            }
            if (_txtConfigPath != null) _txtConfigPath.BackColor = UiTheme.Current.ButtonFace;
        }

        private static System.Collections.Generic.IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control c in root.Controls)
            {
                yield return c;
                foreach (Control d in Descendants(c)) yield return d;
            }
        }

        /// <summary>
        /// A themed button sized exactly to its own text. Plain AutoSize together with a shared
        /// FlowLayoutPanel made a wider label share the narrower one's size and clip, so the width
        /// is measured here with TextRenderer.
        /// </summary>
        private Button MakeTextButton(string text)
        {
            return MakeTextButton(text, false);
        }

        /// <summary>A themed button; <paramref name="primary"/> uses the accent fill.</summary>
        private Button MakeTextButton(string text, bool primary)
        {
            var b = new Button { Text = text, AutoSize = false, AutoSizeMode = AutoSizeMode.GrowOnly };
            UiTheme.StyleButton(b, primary);
            Size preferred = TextRenderer.MeasureText(text, b.Font);
            b.Width = preferred.Width + 24;   // padding + focus rectangle
            b.Height = 28;
            b.Margin = new Padding(0, 2, 6, 2);
            return b;
        }
        private void BuildRulesPane(Control host)
        {
            var pane = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12, 4, 12, 6), BackColor = UiTheme.Current.Window };
            pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));

            // --- left: rules list ---
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblRules = UiTheme.HeadingLabel("Rules");

            _lvRules = new ListView();
            _lvRules.Dock = DockStyle.Fill;
            _lvRules.View = View.Details;
            _lvRules.CheckBoxes = true;
            _lvRules.HideSelection = false;
            _lvRules.MultiSelect = false;
            _lvRules.ShowItemToolTips = true;
            UiTheme.StyleList(_lvRules);
            _lvRules.Columns.Add("Rule", 140);
            _lvRules.Columns.Add("Summary", 200);
            _lvRules.Columns.Add("Vol", 46, HorizontalAlignment.Right);
            _lvRules.Resize += delegate
            {
                int fixedWidth = 140 + 46;
                int target = Math.Max(120, _lvRules.ClientSize.Width - fixedWidth - 2);
                if (_lvRules.Columns[1].Width != target) _lvRules.Columns[1].Width = target;
            };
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

            // Rule actions.
            //
            // Deliberately NO "Edit" button: selecting a rule already opens it in the editor on the
            // right, and double-click focuses the name, so an Edit button did nothing the selection
            // had not already done.
            //
            // Deliberately NO "Up"/"Down" buttons: drag-to-reorder already covers this, and list
            // order is just priority. The tip below makes the drag discoverable instead.
            var btnRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Margin = new Padding(0, 6, 0, 0)
            };
            _btnAdd = MakeTextButton("Add rule", true);
            _btnDuplicate = MakeTextButton("Duplicate");
            _btnDelete = MakeTextButton("Delete");
            _btnTest = MakeTextButton("Test sound");
            btnRow.Controls.AddRange(new Control[] { _btnAdd, _btnDuplicate, _btnDelete, UiTheme.Separator(), _btnTest });

            var lblDragHint = UiTheme.HintLabel("Drag to reorder · first match wins");
            lblDragHint.Margin = new Padding(0, 4, 0, 0);

            var buttonStack = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(0)
            };
            buttonStack.Controls.Add(btnRow);
            buttonStack.Controls.Add(lblDragHint);

            var leftInner = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = Color.Transparent, Padding = new Padding(12, 10, 12, 10) };
            leftInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            leftInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            leftInner.Controls.Add(lblRules, 0, 0);
            leftInner.Controls.Add(_lvRules, 0, 1);
            leftInner.Controls.Add(buttonStack, 0, 2);
            left.Controls.Add(UiTheme.Card(leftInner), 0, 0);

            // --- right: editor ---
            _lblNoSelection = new Label
            {
                Text = "No rule selected.\n\nSelect a rule on the left to edit it,\nor press Add to create one.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = UiTheme.Current.TextMuted,
                Font = UiTheme.Body
            };

            _pnlEditor = new Panel { Dock = DockStyle.Fill, Visible = false, AutoScroll = true };

            var ed = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(12, 8, 12, 4), BackColor = UiTheme.Current.Surface };
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            int row = 0;
            AddField(ed, row++, "Name", out _txtName);
            AddField(ed, row++, "Keywords", out _txtKeywords);
            var lblKwHint = UiTheme.HintLabel("comma-separated · whole words · * matches everything");
            ed.Controls.Add(lblKwHint, 1, row++);
            ed.SetColumnSpan(lblKwHint, 2);

            ed.Controls.Add(UiTheme.FieldLabel("Channel"), 0, row);
            _cboChannel = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left, Width = 160 };
            _cboChannel.Items.AddRange(new object[] { "any", "guild", "party", "whisper", "trade", "global", "local", "system", "other" });
            ed.Controls.Add(_cboChannel, 1, row++);

            ed.Controls.Add(new Label { Text = "", AutoSize = true }, 0, row);
            _chkMatchAll = new CheckBox { Text = "Match all messages in this channel (ignore keywords)", AutoSize = true };
            ed.Controls.Add(_chkMatchAll, 1, row++);
            ed.SetColumnSpan(_chkMatchAll, 2);

            AddField(ed, row++, "From player", out _txtFromPlayer);
            var lblFromHint = UiTheme.HintLabel("blank = anyone · comma-separated · * wildcard, e.g. Ben*");
            ed.Controls.Add(lblFromHint, 1, row++);
            ed.SetColumnSpan(lblFromHint, 2);

            ed.Controls.Add(UiTheme.FieldLabel("Sound"), 0, row);
            var soundRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(0)
            };
            _txtSoundPath = new TextBox { Width = 330, Margin = new Padding(3, 4, 3, 4) };
            // One picker instead of two: the folder variant opened the same file dialog, and the
            // user can navigate to any folder inside it, so "Browse folder" was redundant.
            _btnBrowseSound = MakeTextButton("Browse");
            _btnClearSound = MakeTextButton("Use default");
            soundRow.Controls.Add(_txtSoundPath);
            soundRow.Controls.Add(_btnBrowseSound);
            soundRow.Controls.Add(_btnClearSound);
            var soundTip = new ToolTip();
            soundTip.SetToolTip(_btnBrowseSound, "Choose a .wav or .mp3 to play for this rule");
            soundTip.SetToolTip(_btnClearSound, "Clear the path and use the bundled default sound");
            ed.Controls.Add(soundRow, 1, row++);
            ed.SetColumnSpan(soundRow, 2);
            var lblSoundHint = UiTheme.HintLabel("blank = bundled default sound");
            ed.Controls.Add(lblSoundHint, 1, row++);
            ed.SetColumnSpan(lblSoundHint, 2);

            // Volume and Cooldown share a row: both are short numeric settings, and putting them
            // side by side keeps the whole form inside the pane without needing to scroll.
            var numRow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(0)
            };
            numRow.Controls.Add(UiTheme.FieldLabel("Volume"));
            _numRuleVolume = new NumericUpDown { Minimum = 0, Maximum = 100, Width = 64, Margin = new Padding(0, 4, 18, 4) };
            numRow.Controls.Add(_numRuleVolume);
            numRow.Controls.Add(UiTheme.FieldLabel("Cooldown (ms)"));
            _numCooldown = new NumericUpDown { Minimum = 0, Maximum = 600000, Increment = 100, Width = 84, Margin = new Padding(0, 4, 0, 4) };
            numRow.Controls.Add(_numCooldown);
            ed.Controls.Add(new Label { Text = "", AutoSize = true }, 0, row);
            ed.Controls.Add(numRow, 1, row++);
            ed.SetColumnSpan(numRow, 2);

            ed.Controls.Add(new Label { Text = "", AutoSize = true }, 0, row);
            _chkEnabled = new CheckBox { Text = "Enabled", AutoSize = true };
            ed.Controls.Add(_chkEnabled, 1, row++);

            _pnlEditor.Controls.Add(ed);

            // Apply is a primary action, so it is pinned to the bottom of the editor pane rather
            // than being the last row that can scroll out of view in a short pane.
            var applyBar = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(12, 6, 12, 6), BackColor = UiTheme.Current.Surface };
            _btnApply = MakeTextButton("Apply", true);
            _btnApply.Dock = DockStyle.Left;
            _btnApply.Width = 92;
            applyBar.Controls.Add(_btnApply);
            _pnlEditor.Controls.Add(applyBar);

            // The scrollable form must not run underneath the pinned bar.
            ed.Dock = DockStyle.Fill;
            ed.AutoScroll = true;
            ed.GrowStyle = TableLayoutPanelGrowStyle.AddRows;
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
            t.Controls.Add(UiTheme.FieldLabel(label), 0, row);
            box = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 3, 4, 3) };
            t.Controls.Add(box, 1, row);
            t.SetColumnSpan(box, 2);
        }

        private static ToolStripStatusLabel MetricLabel(string text)
        {
            return new ToolStripStatusLabel(text)
            {
                Font = UiTheme.Small,
                ForeColor = UiTheme.Current.TextMuted,
                BorderSides = ToolStripStatusLabelBorderSides.Right,
                BorderStyle = Border3DStyle.Etched
            };
        }

        private static Control LegendSwatch(string text, Color colour)
        {
            var host = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Margin = new Padding(0, 6, 12, 0)
            };
            host.Controls.Add(new Panel { Width = 8, Height = 8, BackColor = colour, Margin = new Padding(0, 5, 5, 0) });
            host.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = UiTheme.Current.TextMuted, Font = UiTheme.Small, Margin = new Padding(0) });
            return host;
        }

        private void BuildEventPane(Control host)
        {
            var p = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Padding = new Padding(10, 6, 10, 8), BackColor = UiTheme.Current.Surface };
            p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            p.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var header = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            header.Controls.Add(new Label
            {
                Text = "Match log",
                AutoSize = true,
                Font = UiTheme.Heading,
                ForeColor = UiTheme.Current.TextPrimary,
                Margin = new Padding(0, 4, 12, 0)
            });
            // Colour legend mirrors the row colours, so the states are self-explanatory.
            header.Controls.Add(LegendSwatch("played", Color.FromArgb(22, 128, 61)));
            header.Controls.Add(LegendSwatch("muted", Color.FromArgb(176, 106, 0)));
            header.Controls.Add(LegendSwatch("on cooldown", UiTheme.Current.TextMuted));
            header.Controls.Add(new Panel { Width = 12, Height = 1, Margin = new Padding(0) });

            var btnClearLog = MakeTextButton("Clear log");
            btnClearLog.Click += (s, e) => { _core.ClearEvents(); RefreshEvents(); };
            header.Controls.Add(btnClearLog);

            var btnResetCensus = MakeTextButton("Reset counts");
            btnResetCensus.Click += (s, e) =>
            {
                var n = _core.Notifier;
                if (n != null) n.ResetCensus();
            };
            header.Controls.Add(btnResetCensus);

            p.BackColor = UiTheme.Current.Surface;
            p.Controls.Add(header, 0, 0);

            _lvEvents = new ListView();
            _lvEvents.Dock = DockStyle.Fill;
            _lvEvents.View = View.Details;
            _lvEvents.MultiSelect = true;
            _lvEvents.HideSelection = true;
            UiTheme.StyleList(_lvEvents);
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
            _chkDebugLog.Checked = c.DebugLog;
            _txtConfigPath.Text = c.ConfigPath;
            _txtCharacterNames.Text = c.CharacterNames;
            _cboTheme.SelectedIndex = UiTheme.IndexOf(c.Theme);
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
            if (!IsLoaded) return;
            _editingIndex = index;

            if (index < 0 || index >= _core.Config.Rules.Count)
            {
                // §10.2: the editor is hidden when unused, not left showing stale values.
                _lblNoSelection.Visible = true;
                _pnlEditor.Visible = false;
                _btnDuplicate.Enabled = _btnDelete.Enabled = false;
                _btnTest.Enabled = false;
                return;
            }

            _btnDuplicate.Enabled = _btnDelete.Enabled = true;
            _btnTest.Enabled = true;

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

        /// <summary>
        /// Shared guard for list and editor events.
        ///
        /// WinForms raises ItemChecked, SelectedIndexChanged and CellClick synchronously from inside
        /// the native ListView's WndProc. During startup those can fire while the window is still
        /// being constructed, i.e. before fields such as _core or the editor textboxes are assigned,
        /// which threw a NullReferenceException from OnRuleChecked. Every handler now checks this
        /// first and returns quietly until construction is finished.
        /// </summary>
        private bool IsLoaded
        {
            get { return _core != null && _txtName != null && _lvRules != null; }
        }

        private void OnRuleChecked()
        {
            try
            {
                OnRuleCheckedCore();
            }
            catch (Exception ex)
            {
                // This handler fires from the native ListView window procedure, where an unhandled
                // exception is fatal. Log the state and carry on rather than take the app down.
                string core = _core == null ? "null" : "set";
                string txt = _txtName == null ? "null" : "set";
                string list = _lvRules == null ? "null" : "set";
                string items = _lvRules == null ? "n/a" : _lvRules.Items.Count.ToString();
                string rules = _core == null || _core.Config == null ? "n/a" : _core.Config.Rules.Count.ToString();
                Log.Error("OnRuleChecked failed: " + ex.GetType().Name +
                          " | core=" + core + " txtName=" + txt + " lvRules=" + list +
                          " items=" + items + " rules=" + rules +
                          " || " + ex.StackTrace, null);
            }
        }

        private void OnRuleCheckedCore()
        {
            if (!IsLoaded || _loading) return;
            // Sync checkbox state back into the model.
            for (int i = 0; i < _lvRules.Items.Count && i < _core.Config.Rules.Count; i++)
            {
                var r = _core.Config.Rules[i];
                r.Enabled = _lvRules.Items[i].Checked;
                _lvRules.Items[i].ForeColor = r.Enabled ? UiTheme.Current.TextPrimary : UiTheme.Current.TextMuted;
            }
            SaveAndRebuild();
        }

        /// <summary>
        /// Neutralise the default checkbox click behaviour.
        ///
        /// With CheckBoxes enabled, a single click on a row toggles its checkbox. That means clicking
        /// a rule to edit it also enabled or disabled it, which silently changed whether it fires.
        /// Checking is now driven solely by the checkbox glyph (MouseDown), so a click elsewhere on
        /// the row only selects the rule.
        /// </summary>
        private void HookCheckboxToggling()
        {
            _lvRules.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;

                ListViewHitTestInfo hit;
                try { hit = _lvRules.HitTest(e.Location); }
                catch (ArgumentOutOfRangeException) { return; }   // empty list
                if (hit.Item == null) return;

                // The checkbox glyph occupies the left side of the row, before the first column text.
                int checkWidth = 20;
                if (e.X <= checkWidth) return;   // already handled by MouseDown

                // Anywhere else in the row: keep the rule's enabled state exactly as it was.
                if (hit.Item.Checked == _core.Config.Rules[hit.Item.Index].Enabled) return;
                _loading = true;
                hit.Item.Checked = _core.Config.Rules[hit.Item.Index].Enabled;
                _loading = false;
            };

            _lvRules.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                ListViewHitTestInfo hit;
                try { hit = _lvRules.HitTest(e.Location); }
                catch (ArgumentOutOfRangeException) { return; }
                if (hit.Item == null) return;

                int checkWidth = 20;
                if (e.X > checkWidth) return;

                // Toggle explicitly, and swallow the default click so it does not double-toggle.
                hit.Item.Checked = !hit.Item.Checked;
                hit.Item.ForeColor = hit.Item.Checked ? UiTheme.Current.TextPrimary : UiTheme.Current.TextMuted;
                OnRuleChecked();
            };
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
            c.DebugLog = _chkDebugLog.Checked;
            c.CharacterNames = _txtCharacterNames.Text.Trim();
            SaveAndRebuild();
        }

        private void SaveAndRebuild()
        {
            string err = _core.Config.Save();
            if (err != null)
            {
                Log.Error("config save failed: " + err, null);
            }
            else if (_lastSavedGame != _core.Config.Game)
            {
                // Verify the choice actually reached disk. Settings such as which game is being
                // logged are easy to lose silently if a write is rejected, so read it back once
                // when it changes rather than assuming Save() succeeded.
                AppConfig check = AppConfig.Load(_core.Config.ConfigPath);
                if (check.Game != _core.Config.Game)
                    Log.Error("game choice did not persist: memory=" + _core.Config.Game +
                              " disk=" + check.Game, null);
                else
                    Log.Info("game choice saved: " + _core.Config.Game);
                _lastSavedGame = _core.Config.Game;
            }
            _core.RebuildNotifier();
        }

        /// <summary>Last game value confirmed on disk, so the read-back runs only on change.</summary>
        private string _lastSavedGame;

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

        /// <summary>
        /// Keep the rules/editor row tall enough for its buttons and Apply, and let the match log
        /// take whatever is left. Opening the Advanced panel shrinks the available height, so the
        /// splitter has to be re-clamped or the bottom of the editor is cut off.
        /// </summary>
        private void ApplySplitSizing()
        {
            if (_split == null) return;
            try
            {
                // SplitterDistance does NOT throw for out-of-range values: the control silently
                // clamps it (measured). Read it back rather than assuming an assignment took, and
                // always keep it inside the current height, otherwise Panel1 is laid out taller than
                // its container and the bottom of the editor (the Apply button) is cut off.
                int height = _split.Height;
                if (height <= 0) return;

                int maximum = height - _split.Panel2MinSize - _split.SplitterWidth - 2;
                if (maximum < 1) return;

                int desired = Math.Min(500, maximum);
                if (desired < 1) return;

                _split.SplitterDistance = desired;

                if (_split.SplitterDistance > height - _split.SplitterWidth - 2)
                {
                    // Belt and braces: force the splitter to the lowest workable position.
                    _split.SplitterDistance = Math.Max(1, height - _split.SplitterWidth - 2);
                }
            }
            catch (InvalidOperationException)
            {
                // Transient during layout; the next Resize pass corrects it.
            }
            catch (ArgumentOutOfRangeException)
            {
            }
        }

        private void ApplySplitSizingSafe(object sender, EventArgs e)
        {
            ApplySplitSizing();
        }

        /// <summary>True when the Advanced section is currently expanded.</summary>
        public bool IsAdvancedExpanded { get { return _grpAdvanced != null && _grpAdvanced.Visible; } }

        /// <summary>Expand or collapse the Advanced section (used when rebuilding for a theme).</summary>
        public void SetAdvancedExpanded(bool expanded)
        {
            if (_grpAdvanced == null) return;
            _grpAdvanced.Visible = expanded;
            _grpAdvanced.PerformLayout();
            PerformLayout();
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
