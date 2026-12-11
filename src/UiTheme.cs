using System;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatNotifier
{
    /// <summary>
    /// One colour scheme. Text colours are chosen for readable contrast against their backgrounds;
    /// <see cref="UiTheme.EnsureContrast"/> enforces a minimum ratio so a palette cannot ship
    /// unreadable text.
    /// </summary>
    public sealed class Palette
    {
        public string Id = "";
        public string DisplayName = "";

        public Color Window;        // form background
        public Color Surface;       // cards, lists, editors
        public Color Input;         // text boxes, combo boxes
        public Color Border;        // card and input outlines
        public Color Divider;       // separators, list header rules
        public Color TextPrimary;
        public Color TextMuted;
        public Color TextOnAccent;
        public Color Accent;
        public Color AccentHover;
        public Color ButtonFace;    // secondary button fill
        public Color ButtonHover;
        public Color ButtonPress;
        public Color Selection;     // selected row in a list
        public Color SelectionText;

        public Color Success;       // "played" rows
        public Color Warning;       // "muted" rows
    }

    /// <summary>
    /// Visual styling for the settings window.
    ///
    /// Everything is applied through ordinary control properties (colour, padding, border style,
    /// double buffering). No owner-drawing beyond a hairline rectangle, no custom controls, no
    /// dependencies, and no behaviour changes.
    /// </summary>
    public static class UiTheme
    {
        // ---------------------------------------------------------------- palettes

        /// <summary>
        /// The default. Mid-grey canvas with white cards and near-black text: the original theme was
        /// too washed out (a 250,250,252 canvas with a 222,225,231 border is barely visible).
        /// </summary>
        public static Palette Sand()
        {
            var p = new Palette();
            p.Id = "sand";
            p.DisplayName = "Sand (light)";
            p.Window = Color.FromArgb(233, 231, 225);
            p.Surface = Color.FromArgb(255, 255, 255);
            p.Input = Color.FromArgb(252, 252, 253);
            p.Border = Color.FromArgb(126, 121, 112);
            p.Divider = Color.FromArgb(196, 192, 185);
            p.TextPrimary = Color.FromArgb(26, 26, 28);
            p.TextMuted = Color.FromArgb(90, 92, 98);
            p.TextOnAccent = Color.FromArgb(255, 255, 255);
            p.Accent = Color.FromArgb(146, 93, 16);
            p.AccentHover = Color.FromArgb(120, 76, 12);
            p.ButtonFace = Color.FromArgb(250, 249, 247);
            p.ButtonHover = Color.FromArgb(238, 235, 229);
            p.ButtonPress = Color.FromArgb(224, 220, 213);
            p.Selection = Color.FromArgb(42, 78, 130);
            p.SelectionText = Color.FromArgb(255, 255, 255);
            p.Success = Color.FromArgb(16, 104, 46);
            p.Warning = Color.FromArgb(150, 86, 0);
            return p;
        }

        /// <summary>A cool grey-blue scheme with a deeper canvas for stronger separation.</summary>
        public static Palette Slate()
        {
            var p = new Palette();
            p.Id = "slate";
            p.DisplayName = "Slate (cool)";
            p.Window = Color.FromArgb(214, 220, 228);
            p.Surface = Color.FromArgb(248, 250, 253);
            p.Input = Color.FromArgb(255, 255, 255);
            p.Border = Color.FromArgb(104, 118, 136);
            p.Divider = Color.FromArgb(186, 196, 208);
            p.TextPrimary = Color.FromArgb(18, 26, 36);
            p.TextMuted = Color.FromArgb(78, 88, 102);
            p.TextOnAccent = Color.FromArgb(255, 255, 255);
            p.Accent = Color.FromArgb(32, 96, 168);
            p.AccentHover = Color.FromArgb(24, 76, 136);
            p.ButtonFace = Color.FromArgb(240, 244, 249);
            p.ButtonHover = Color.FromArgb(226, 233, 241);
            p.ButtonPress = Color.FromArgb(210, 219, 230);
            p.Selection = Color.FromArgb(22, 66, 118);
            p.SelectionText = Color.FromArgb(255, 255, 255);
            p.Success = Color.FromArgb(12, 100, 44);
            p.Warning = Color.FromArgb(150, 82, 0);
            return p;
        }

        /// <summary>
        /// High contrast: white on black, thicker separation. Aimed at anybody who finds the
        /// standard themes hard to read on a bright monitor.
        /// </summary>
        public static Palette Night()
        {
            var p = new Palette();
            p.Id = "night";
            p.DisplayName = "Night (high contrast)";
            p.Window = Color.FromArgb(0, 0, 0);
            p.Surface = Color.FromArgb(16, 16, 18);
            p.Input = Color.FromArgb(28, 28, 31);
            p.Border = Color.FromArgb(142, 142, 150);
            p.Divider = Color.FromArgb(70, 70, 76);
            p.TextPrimary = Color.FromArgb(255, 255, 255);
            p.TextMuted = Color.FromArgb(198, 198, 204);
            p.TextOnAccent = Color.FromArgb(0, 0, 0);
            p.Accent = Color.FromArgb(255, 200, 64);
            p.AccentHover = Color.FromArgb(255, 220, 120);
            p.ButtonFace = Color.FromArgb(32, 32, 36);
            p.ButtonHover = Color.FromArgb(52, 52, 58);
            p.ButtonPress = Color.FromArgb(18, 18, 20);
            p.Selection = Color.FromArgb(255, 200, 64);
            p.SelectionText = Color.FromArgb(0, 0, 0);
            p.Success = Color.FromArgb(112, 232, 148);
            p.Warning = Color.FromArgb(255, 176, 80);
            return p;
        }

        /// <summary>
        /// A warm, dark red-brown scheme in the spirit of the game's own UI.
        /// </summary>
        public static Palette Ember()
        {
            var p = new Palette();
            p.Id = "ember";
            p.DisplayName = "Ember (dark)";
            p.Window = Color.FromArgb(26, 21, 19);
            p.Surface = Color.FromArgb(40, 33, 30);
            p.Input = Color.FromArgb(52, 43, 39);
            p.Border = Color.FromArgb(150, 118, 88);
            p.Divider = Color.FromArgb(80, 64, 56);
            p.TextPrimary = Color.FromArgb(243, 236, 228);
            p.TextMuted = Color.FromArgb(196, 180, 166);
            p.TextOnAccent = Color.FromArgb(26, 21, 19);
            p.Accent = Color.FromArgb(226, 152, 48);
            p.AccentHover = Color.FromArgb(245, 176, 74);
            p.ButtonFace = Color.FromArgb(56, 46, 41);
            p.ButtonHover = Color.FromArgb(74, 61, 54);
            p.ButtonPress = Color.FromArgb(38, 31, 28);
            p.Selection = Color.FromArgb(226, 152, 48);
            p.SelectionText = Color.FromArgb(26, 21, 19);
            p.Success = Color.FromArgb(132, 214, 140);
            p.Warning = Color.FromArgb(255, 186, 96);
            return p;
        }

        private static readonly Palette[] AllPalettes = { Sand(), Slate(), Night(), Ember() };

        public static Palette[] Palettes { get { return (Palette[])AllPalettes.Clone(); } }

        /// <summary>The palette currently applied to the UI.</summary>
        public static Palette Current { get; private set; }

        static UiTheme()
        {
            Current = Sand();
        }

        public static Palette ById(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                foreach (Palette p in AllPalettes)
                {
                    if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) return p;
                }
            }
            return AllPalettes[0];
        }

        public static string[] Ids()
        {
            var ids = new string[AllPalettes.Length];
            for (int i = 0; i < AllPalettes.Length; i++) ids[i] = AllPalettes[i].Id;
            return ids;
        }

        public static int IndexOf(string id)
        {
            for (int i = 0; i < AllPalettes.Length; i++)
            {
                if (string.Equals(AllPalettes[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return 0;
        }

        /// <summary>Select the palette used by controls created after this call.</summary>
        public static void Use(string id)
        {
            Current = ById(id);
        }

        // ---------------------------------------------------------------- fonts

        public static readonly Font Heading = new Font("Segoe UI Semibold", 10.5f, FontStyle.Regular);
        public static readonly Font Body = new Font("Segoe UI", 9f, FontStyle.Regular);
        public static readonly Font Small = new Font("Segoe UI", 8.25f, FontStyle.Regular);
        public static readonly Font Metric = new Font("Segoe UI Semibold", 9.5f, FontStyle.Regular);

        // ---------------------------------------------------------------- contrast

        /// <summary>WCAG relative luminance of a colour.</summary>
        public static double Luminance(Color c)
        {
            Func<int, double> channel = v =>
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            };
            return 0.2126 * channel(c.R) + 0.7152 * channel(c.G) + 0.0722 * channel(c.B);
        }

        /// <summary>WCAG contrast ratio between two colours, from 1.0 (identical) to 21.0.</summary>
        public static double ContrastRatio(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            double lighter = Math.Max(la, lb), darker = Math.Min(la, lb);
            return (lighter + 0.05) / (darker + 0.05);
        }

        /// <summary>
        /// WCAG AA needs 4.5:1 for body text and 3.0:1 for large text and UI boundaries. The palette
        /// is validated against that so a future colour tweak cannot quietly ship unreadable text.
        /// </summary>
        public const double MinTextContrast = 4.5;
        public const double MinUiContrast = 3.0;

        /// <summary>Every contrast problem in a palette; empty means it passes.</summary>
        public static System.Collections.Generic.List<string> Audit(Palette p)
        {
            var problems = new System.Collections.Generic.List<string>();

            CheckContrast(problems, "text on window", p.TextPrimary, p.Window, MinTextContrast);
            CheckContrast(problems, "text on surface", p.TextPrimary, p.Surface, MinTextContrast);
            CheckContrast(problems, "text on input", p.TextPrimary, p.Input, MinTextContrast);
            CheckContrast(problems, "muted text on surface", p.TextMuted, p.Surface, MinTextContrast);
            CheckContrast(problems, "muted text on window", p.TextMuted, p.Window, MinTextContrast);
            CheckContrast(problems, "text on button", p.TextPrimary, p.ButtonFace, MinTextContrast);
            CheckContrast(problems, "text on accent", p.TextOnAccent, p.Accent, MinTextContrast);
            CheckContrast(problems, "selection text", p.SelectionText, p.Selection, MinTextContrast);
            CheckContrast(problems, "success text", p.Success, p.Surface, MinTextContrast);
            CheckContrast(problems, "warning text", p.Warning, p.Surface, MinTextContrast);
            CheckContrast(problems, "border vs surface", p.Border, p.Surface, MinUiContrast);
            CheckContrast(problems, "border vs window", p.Border, p.Window, MinUiContrast);
            CheckContrast(problems, "accent vs surface", p.Accent, p.Surface, MinUiContrast);
            return problems;
        }

        private static void CheckContrast(System.Collections.Generic.List<string> problems,
                                          string what, Color fg, Color bg, double minimum)
        {
            double r = ContrastRatio(fg, bg);
            if (r < minimum)
                problems.Add(what + ": " + r.ToString("0.00") + ":1 (needs " + minimum.ToString("0.0") + ":1)");
        }

        /// <summary>
        /// Nudge a foreground colour towards black or white until it meets the minimum ratio against
        /// the background. A safety net for muted or status colours on unusual backgrounds.
        /// </summary>
        public static Color EnsureContrast(Color fg, Color bg, double minimum)
        {
            if (ContrastRatio(fg, bg) >= minimum) return fg;

            Color black = Color.Black, white = Color.White;
            bool preferDark = ContrastRatio(black, bg) > ContrastRatio(white, bg);
            Color target = preferDark ? black : white;

            // Walk from the original colour towards the extreme until the ratio is met.
            for (int step = 1; step <= 20; step++)
            {
                double t = step / 20.0;
                Color blended = Color.FromArgb(
                    (int)Math.Round(fg.R + (target.R - fg.R) * t),
                    (int)Math.Round(fg.G + (target.G - fg.G) * t),
                    (int)Math.Round(fg.B + (target.B - fg.B) * t));
                if (ContrastRatio(blended, bg) >= minimum) return blended;
            }
            return target;
        }

        // ---------------------------------------------------------------- factories

        /// <summary>Apply the window-level look: background and the default body font.</summary>
        public static void ApplyWindow(Form form)
        {
            Palette p = Current;
            form.BackColor = p.Window;
            form.ForeColor = p.TextPrimary;
            form.Font = Body;
        }

        /// <summary>A section title, e.g. "Rules" or "Match log".</summary>
        public static Label HeadingLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = Heading,
                ForeColor = Current.TextPrimary,
                Margin = new Padding(0, 2, 12, 4)
            };
        }

        /// <summary>A hint line under a field.</summary>
        public static Label HintLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = Small,
                ForeColor = Current.TextMuted,
                Margin = new Padding(2, 0, 0, 4)
            };
        }

        /// <summary>A form field label, vertically centred next to its control.</summary>
        public static Label FieldLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Current.TextPrimary,
                Margin = new Padding(2, 6, 10, 6)
            };
        }

        /// <summary>Style a text-ish input so it reads as a field rather than a white void.</summary>
        public static void StyleInput(Control c)
        {
            Palette p = Current;
            c.BackColor = c.Enabled ? p.Input : p.ButtonFace;
            c.ForeColor = p.TextPrimary;
            if (c is TextBox) ((TextBox)c).BorderStyle = BorderStyle.FixedSingle;
            if (c is NumericUpDown) ((NumericUpDown)c).BorderStyle = BorderStyle.FixedSingle;
        }

        public static void StyleCheck(CheckBox c)
        {
            c.ForeColor = Current.TextPrimary;
            c.BackColor = Color.Transparent;
        }

        public static void StyleRadio(RadioButton r)
        {
            r.ForeColor = Current.TextPrimary;
            r.BackColor = Color.Transparent;
        }

        /// <summary>A card: a surface with a visible border, with its content inset so the border
        /// never overlaps a control.</summary>
        public static Panel Card(Control inner)
        {
            Palette p = Current;
            var card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = p.Surface,
                Padding = new Padding(1),
                Margin = new Padding(0)
            };
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                var panel = (Panel)s;
                using (var pen = new Pen(p.Border))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
                }
            };
            inner.Dock = DockStyle.Fill;
            card.Controls.Add(inner);
            return card;
        }

        /// <summary>Style a ListView as a data table with a clearly readable selection.</summary>
        public static void StyleList(ListView lv)
        {
            // ListView does not expose selection colours as properties in WinForms, so a dark theme
            // keeps the system highlight (which follows the OS "accent colour").
            Palette p = Current;
            lv.BorderStyle = BorderStyle.None;
            lv.BackColor = p.Surface;
            lv.ForeColor = p.TextPrimary;
            lv.Font = Body;
            lv.GridLines = false;
            lv.FullRowSelect = true;
            // Redrawing rows that change colour flickers without this.
            typeof(Control)
                .GetMethod("SetStyle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(lv, new object[] { ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true });
        }

        /// <summary>Style a button: flat, with visible edges and a distinct hover/press state.</summary>
        public static void StyleButton(Button b, bool primary)
        {
            Palette p = Current;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.BackColor = primary ? p.Accent : p.ButtonFace;
            b.ForeColor = primary ? p.TextOnAccent : p.TextPrimary;
            b.Font = Body;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderColor = primary ? p.AccentHover : p.Border;
            b.FlatAppearance.MouseOverBackColor = primary ? p.AccentHover : p.ButtonHover;
            b.FlatAppearance.MouseDownBackColor = primary ? p.AccentHover : p.ButtonPress;
            b.Cursor = Cursors.Hand;
        }

        /// <summary>A flat text link that looks like a secondary action.</summary>
        public static void StyleLink(LinkLabel l)
        {
            Palette p = Current;
            Color link = EnsureContrast(p.Accent, p.Window, MinTextContrast);
            l.LinkColor = link;
            l.ActiveLinkColor = EnsureContrast(p.AccentHover, p.Window, MinTextContrast);
            l.VisitedLinkColor = link;
            l.Font = Small;
            l.BackColor = Color.Transparent;
        }

        /// <summary>A vertical separator for horizontal button rows.</summary>
        public static Control Separator()
        {
            return new Panel
            {
                Width = 1,
                Height = 20,
                BackColor = Current.Divider,
                Margin = new Padding(8, 5, 8, 5)
            };
        }
    }
}
