using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Windows.Forms;

namespace DrvInstaller
{
    // drvinst's look (UI 시안 B, workbench), used by every window: flat controls on dark or light panels, one
    // blue accent for the main actions and ticks, Windows' scrollbars and title bar in the same mode.
    // Dark or light (ini Theme=); Toggle switches the open windows.
    static class Dark
    {
        public static Color Back, Panel, Field, Border, Border2, Text, Muted, Disabled, Accent, OnAccent, Good, Selected, Bad, Info;
        // UI 시안 B's own tokens (the pack window): a card, a picked list item, a selected row and candidate, lines
        // between regions, a list's progress track, the picked segment, a dashed button, second and third text,
        // a filter chip, a warning badge, the status dot.
        public static Color Card, NavOn, RowSel, CandSel, Line, Track, SegOn, SegOnText, Dash, Text2, Text3, ChipBack, ChipText, WarnBack, WarnText, Ok;
        public static bool Light { get; private set; }

        static Dark() { Use(false); }

        // Every entry differs from the others and from every entry of the other mode: Toggle maps a color to
        // the new mode by its value (a light white that is also a dark entry gets mapped twice).
        static Color[] Palette()
        {
            return new[] { Back, Panel, Field, Border, Border2, Text, Muted, Disabled, Accent, OnAccent, Good, Selected, Bad, Info,
                           Card, NavOn, RowSel, CandSel, Line, Track, SegOn, SegOnText, Dash, Text2, Text3, ChipBack, ChipText, WarnBack, WarnText, Ok };
        }

        public static void Use(bool light)
        {
            Light = light;
            // Back, Panel, Field, Border, Border2, Text, Muted, Disabled, Accent, OnAccent, Good, Selected, Bad, Info
            var p = (light
                ? new[] { 0xF6F7F9, 0xFFFFFF, 0xF8F9FB, 0xD5D9E1, 0x8F96A2, 0x16181D, 0x5B616E, 0x868D99, 0x2459D6, 0xFFFFFE /* not Panel's FFFFFF: Toggle maps by value */, 0x17804A, 0xE4ECFA, 0xC4321F, 0x3366CC }
                : new[] { 0x0F1115, 0x13161C, 0x1A1F28, 0x2B313C, 0x6B7480, 0xE8EAEE, 0x9AA1AE, 0x7A838E, 0x5B9BFF, 0x0B1020, 0x7FD1A8, 0x1F2A3D, 0xFF8A7A, 0x7AA7FF })
                .Select(rgb => Color.FromArgb(255, Color.FromArgb(rgb))).ToArray();
            Back = p[0]; Panel = p[1]; Field = p[2]; Border = p[3]; Border2 = p[4]; Text = p[5]; Muted = p[6];
            Disabled = p[7]; Accent = p[8]; OnAccent = p[9]; Good = p[10]; Selected = p[11]; Bad = p[12]; Info = p[13];
            // Card, NavOn, RowSel, CandSel, Line, Track, SegOn, SegOnText, Dash, Text2, Text3, ChipBack, ChipText, WarnBack, WarnText, Ok
            // (the mock's values; a few light ones moved by 1 so no two entries are equal)
            var b = (light
                ? new[] { 0xFFFFFD, 0xE9EEF6, 0xEAF1FF, 0xEEF4FF, 0xE4E7EC, 0xE3E6EB, 0xFEFFFF, 0x16181E, 0xB8BEC9, 0x4A505C, 0x333842, 0xE6EEFF, 0x1A43A8, 0xFFF1E0, 0x8A4B00, 0x1F9D57 }
                : new[] { 0x161A21, 0x1F2530, 0x1A2233, 0x18233A, 0x222731, 0x262B35, 0x2B3444, 0xFDFEFF /* not light Panel's FFFFFF: Toggle maps by value */, 0x3A414E, 0xB7BDC8, 0xD3D7DE, 0x1D2A40, 0xA9C9FF, 0x3A2A12, 0xFFC27A, 0x3DD68C })
                .Select(rgb => Color.FromArgb(255, Color.FromArgb(rgb))).ToArray();
            Card = b[0]; NavOn = b[1]; RowSel = b[2]; CandSel = b[3]; Line = b[4]; Track = b[5]; SegOn = b[6]; SegOnText = b[7];
            Dash = b[8]; Text2 = b[9]; Text3 = b[10]; ChipBack = b[11]; ChipText = b[12]; WarnBack = b[13]; WarnText = b[14]; Ok = b[15];
            CheckSets = new System.Runtime.CompilerServices.ConditionalWeakTable<ListView, ImageList>();   // check images are drawn in the mode's colors
            DarkCheckedListBox.Checks = null;
        }

        // Switch dark <-> light and repaint every open window and themed menu: colors set from the old
        // palette (a muted label, a selected button) become the same entry of the new one.
        public static void Toggle()
        {
            var from = Palette();
            Use(!Light);
            var to = Palette();
            var map = new System.Collections.Generic.Dictionary<int, Color>();
            for (int i = 0; i < from.Length; i++) map[from[i].ToArgb()] = to[i];
            AppMode();
            foreach (Form f in Application.OpenForms.Cast<Form>().ToList()) { Recolor(f, map); f.Invalidate(true); }
            foreach (var w in Strips.ToList())
            {
                var strip = w.Target as ToolStrip;
                if (strip == null || strip.IsDisposed) { Strips.Remove(w); continue; }
                RecolorStrip(strip, map);
            }
        }

        static void Recolor(Control c, System.Collections.Generic.Dictionary<int, Color> map)
        {
            Color to;
            if (map.TryGetValue(c.BackColor.ToArgb(), out to) && to != c.BackColor) c.BackColor = to;
            if (map.TryGetValue(c.ForeColor.ToArgb(), out to) && to != c.ForeColor) c.ForeColor = to;
            if (c is Form) TitleBar((Form)c);
            var strip = c as ToolStrip;
            if (strip != null) { RecolorStrip(strip, map); return; }
            if (c is IOwnPaint) { }   // paints from the palette itself
            else if (c is Button) ColorButton((Button)c);
            else if (c is ButtonBase) ((ButtonBase)c).FlatAppearance.BorderColor = Border2;
            if (c.IsHandleCreated && (c is TextBox || c is ListBox || c is ListView || c is ComboBox || Scrolls(c))) DarkWindow(c.Handle, NativeTheme(c));
            var list = c as ListView;
            if (list != null)
            {
                if (list.OwnerDraw && list.IsHandleCreated) DarkWindow(SendMessage(list.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero), "DarkMode_ItemsView");
                if (list.StateImageList != null) list.StateImageList = CheckImages(list.StateImageList.ImageSize.Width);
                if (!list.VirtualMode)
                    foreach (ListViewItem item in list.Items)
                    {
                        if (map.TryGetValue(item.ForeColor.ToArgb(), out to)) item.ForeColor = to;
                        if (map.TryGetValue(item.BackColor.ToArgb(), out to)) item.BackColor = to;
                    }
            }
            foreach (Control child in c.Controls) Recolor(child, map);
        }

        static void RecolorStrip(ToolStrip strip, System.Collections.Generic.Dictionary<int, Color> map)
        {
            strip.BackColor = Panel;
            strip.ForeColor = Text;
            foreach (ToolStripItem item in strip.Items)
            {
                StripItem(item);
                var host = item as ToolStripControlHost;
                if (host != null) Recolor(host.Control, map);
            }
            strip.Invalidate();
        }

        static readonly System.Collections.Generic.List<WeakReference> Strips = new System.Collections.Generic.List<WeakReference>();
        // Unchecked, checked, mixed (part of a class ticked), drawn for the dark list.
        public static ImageList CheckImages(int size)
        {
            var images = new ImageList { ImageSize = new Size(size, size), ColorDepth = ColorDepth.Depth32Bit };
            for (int state = 0; state < 3; state++)
            {
                var bmp = new Bitmap(size, size);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    var box = new Rectangle(size / 8, size / 8, size - size / 4 - 1, size - size / 4 - 1);
                    if (state == 0)
                        using (var pen = new Pen(Border2, Math.Max(1, size / 12f))) g.DrawRectangle(pen, box);
                    else
                    {
                        using (var fill = new SolidBrush(Accent)) g.FillRectangle(fill, box);
                        using (var pen = new Pen(OnAccent, Math.Max(1.5f, size / 8f)))
                            if (state == 1) g.DrawLines(pen, new[] { new PointF(box.Left + box.Width * .2f, box.Top + box.Height * .52f), new PointF(box.Left + box.Width * .42f, box.Top + box.Height * .74f), new PointF(box.Left + box.Width * .8f, box.Top + box.Height * .3f) });
                            else g.DrawLine(pen, box.Left + box.Width * .25f, box.Top + box.Height / 2f, box.Right - box.Width * .25f, box.Top + box.Height / 2f);
                    }
                }
                images.Images.Add(bmp);
            }
            return images;
        }

        public const string AccentTag = "accent", CaptionTag = "caption";

        // ---- shared pieces of the windows' layout (UI design F) ----

        public static TableLayoutPanel Row(int n)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = n, Margin = new Padding(0) };
            for (int i = 0; i < n; i++) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return row;
        }

        public static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Muted, Margin = new Padding(3, 12, 3, 4), Tag = CaptionTag };
        }

        public static Label Heading(Control owner, string text, float grow)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font(owner.Font.FontFamily, owner.Font.Size + grow, FontStyle.Bold), Margin = new Padding(3, 3, 12, 3) };
        }

        public static ToolStripMenuItem AddMenu(ToolStrip menu, string text, Action onClick)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += delegate { onClick(); };
            menu.Items.Add(item);
            return item;
        }

        public static void MenuButton(Button b, ContextMenuStrip menu)
        {
            b.AutoSize = true;
            // A press on the button of an open menu closes it before the button gets its Click: that click must not open it again.
            bool justClosed = false, closing = false;
            menu.Closed += (s, e) =>
            {
                if (e.CloseReason != ToolStripDropDownCloseReason.AppClicked || !b.IsHandleCreated) return;
                justClosed = true;   // until this press has been handled: only the button it lands on sees it
                b.BeginInvoke((Action)(() => justClosed = false));
            };
            b.MouseDown += delegate { closing = justClosed; };
            b.Click += delegate { if (!closing) menu.Show(b, new Point(0, b.Height)); };
            b.MouseUp += delegate { closing = false; };   // raised after Click
        }

        // A dialog's buttons, right-aligned on a bar along its bottom; the first is the accent.
        public static FlowLayoutPanel ButtonBar(float k, params Button[] buttons)
        {
            var bar = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Bottom, BackColor = Panel, Padding = new Padding((int)(8 * k)) };
            if (buttons.Length > 0) buttons[0].Tag = AccentTag;
            foreach (var b in buttons.Reverse()) { b.AutoSize = true; b.MinimumSize = new Size((int)(84 * k), 0); bar.Controls.Add(b); }
            return bar;
        }

        // The left list of the windows (owner-drawn ListBox of NavItem): text, count on the right.
        public static void DrawNav(object sender, DrawItemEventArgs e)
        {
            var list = (ListBox)sender;
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            var item = (NavItem)list.Items[e.Index];
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var back = new SolidBrush(selected ? Selected : list.BackColor)) e.Graphics.FillRectangle(back, e.Bounds);
            int bar = Math.Max(2, e.Bounds.Height / 12);
            if (selected) using (var mark = new SolidBrush(Accent)) e.Graphics.FillRectangle(mark, e.Bounds.Left, e.Bounds.Top, bar + 1, e.Bounds.Height);
            // "ticked/total": a thin bar under the text shows how much of the class is ticked
            double share = -1;
            var parts = (item.Count ?? "").Split('/');
            double done, total;
            if (parts.Length == 2 && double.TryParse(parts[0], System.Globalization.NumberStyles.AllowThousands, null, out done)
                && double.TryParse(parts[1], System.Globalization.NumberStyles.AllowThousands, null, out total) && total > 0)
                share = Math.Min(1, done / total);   // the track is the faint Selected color: empty ones must not read as lines
            using (var bold = new Font(list.Font, FontStyle.Bold))
            {
                var font = selected ? bold : list.Font;
                var box = Rectangle.Inflate(e.Bounds, -10, 0);
                if (share >= 0) box.Height -= bar * 3;
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                int countWidth = TextRenderer.MeasureText(item.Count ?? "", list.Font).Width;
                TextRenderer.DrawText(e.Graphics, item.Count, list.Font, box, item.Warn ? Bad : Muted, flags | TextFormatFlags.Right);
                TextRenderer.DrawText(e.Graphics, item.Text, font, new Rectangle(box.Left, box.Top, box.Width - countWidth - 6, box.Height), Text, flags | TextFormatFlags.Left);
                if (share >= 0)
                {
                    var track = new Rectangle(box.Left, box.Bottom + bar / 2, box.Width, bar);
                    using (var b = new SolidBrush(Selected)) e.Graphics.FillRectangle(b, track);
                    using (var b = new SolidBrush(Accent)) e.Graphics.FillRectangle(b, track.Left, track.Top, (int)(track.Width * share), bar);
                }
            }
        }

        public static ListBox NavList(float k)
        {
            var nav = new ListBox { DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, Dock = DockStyle.Fill, ItemHeight = (int)(34 * k) };
            nav.DrawItem += DrawNav;
            return nav;
        }

        // Unthemed, a progress bar takes the colors (themed: light track, green bar).
        static void Progress(ProgressBar bar)
        {
            bar.BackColor = Field; bar.ForeColor = Accent;
            if (bar.IsHandleCreated) SetWindowTheme(bar.Handle, "", ""); else bar.HandleCreated += (s, e) => SetWindowTheme(((Control)s).Handle, "", "");
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static void TitleBar(Form f)
        {
            int on = Light ? 0 : 1;
            try { DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch (Exception) { }   // DWMWA_USE_IMMERSIVE_DARK_MODE; older Windows keeps a light bar
        }

        // Colors every control under root by its kind; buttons tagged AccentTag get the accent.
        // src\packloom.ico, embedded by build.cmd; null when built without it.
        static readonly Icon AppIcon = LoadIcon();
        static Icon LoadIcon()
        {
            using (var s = typeof(Dark).Assembly.GetManifestResourceStream("packloom.ico")) return s == null ? null : new Icon(s);
        }

        public static void Apply(Control root)
        {
            // BackColor and ForeColor are ambient: set on the form (and the panels set by the
            // caller), children inherit them; explicit label colors (muted, good) stay.
            var form = root as Form;
            if (form != null)
            {
                form.BackColor = Back; form.ForeColor = Text;
                if (AppIcon != null) form.Icon = AppIcon;
                if (form.IsHandleCreated) TitleBar(form); else form.HandleCreated += (s, e) => TitleBar((Form)s);
            }
            var strip = root as ToolStrip;
            if (strip != null) { Strip(strip); return; }
            if (root is IOwnPaint) { foreach (Control c in root.Controls) Apply(c); return; }
            var b = root as Button;
            if (b != null)
            {
                b.FlatStyle = FlatStyle.Flat;
                ColorButton(b);
                if (AccentTag.Equals(b.Tag)) b.Font = new Font(b.Font, FontStyle.Bold);
                b.Padding = new Padding(4, 1, 4, 1);
                b.Paint += PaintDisabled;
            }
            else if (root is TextBox || root is ComboBox || root is ListBox || root is ListView)
            {
                root.BackColor = root is ListView || root is ListBox ? Panel : Field;
                root.ForeColor = Text;   // not ambient for these
                if (root is TextBox) ((TextBox)root).BorderStyle = root.Parent is IOwnPaint ? BorderStyle.None : BorderStyle.FixedSingle;   // a search box draws its own
                if (root is ComboBox) Combo((ComboBox)root);
                if (root is ListBox) ((ListBox)root).BorderStyle = BorderStyle.None;
                if (root is ListView) ((ListView)root).BorderStyle = BorderStyle.None;
                if (root is TextBox || root is ListBox || root is ListView)
                {
                    // read at handle creation: the mode may have changed since Apply
                    if (root.IsHandleCreated) DarkWindow(root.Handle, NativeTheme(root));
                    else root.HandleCreated += (s, e) => DarkWindow(((Control)s).Handle, NativeTheme((Control)s));
                }
            }
            else if (root is ProgressBar) Progress((ProgressBar)root);
            else if (Scrolls(root))
            {
                if (root.IsHandleCreated) DarkWindow(root.Handle, NativeTheme(root));
                else root.HandleCreated += (s, e) => DarkWindow(((Control)s).Handle, NativeTheme((Control)s));
            }
            else if (root is ButtonBase) { ((ButtonBase)root).FlatStyle = FlatStyle.Flat; ((ButtonBase)root).FlatAppearance.BorderColor = Border2; root.Paint += PaintDisabled; }   // check and radio boxes

            foreach (Control c in root.Controls) Apply(c);
        }

        // A panel with scroll bars of its own.
        static bool Scrolls(Control c) { return c is Panel && ((Panel)c).AutoScroll; }

        // A button's colors: the accent one filled, the rest a field with a border.
        static void ColorButton(Button b)
        {
            bool accent = AccentTag.Equals(b.Tag);
            b.BackColor = accent ? Accent : b.BackColor == Selected ? Selected : Field;   // Selected = a picked segment or a filter chip
            b.ForeColor = accent ? OnAccent : b.ForeColor == Info ? Info : Text;   // Info = a filter chip's text
            b.FlatAppearance.BorderColor = accent ? Accent : b.BackColor == Selected ? Selected : Border;
            b.FlatAppearance.MouseOverBackColor = accent ? (Light ? ControlPaint.Dark(Accent, .1f) : ControlPaint.Light(Accent, .2f)) : Light ? Selected : Border;
        }

        // The native theme of an edit box or list: Windows' dark ones, or the same light ones.
        // Edit boxes take the text-field theme (CFD; a read-only one ignores ForeColor otherwise);
        // a multiline one and lists take Explorer's, for scroll bars in the mode (CFD's stay light).
        static string NativeTheme(Control c)
        {
            return c is ComboBox || (c is TextBox && !((TextBox)c).Multiline) ? "DarkMode_CFD" : "DarkMode_Explorer";
        }

        // A disabled flat button or check box draws its text embossed in shades of its own
        // background, unreadable on dark: paint it over in the Disabled color.
        static void PaintDisabled(object sender, PaintEventArgs e)
        {
            var c = (ButtonBase)sender;
            if (c.Enabled) return;
            var g = e.Graphics;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (c.UseMnemonic ? 0 : TextFormatFlags.NoPrefix);
            if (c is Button)
            {
                using (var back = new SolidBrush(Field)) g.FillRectangle(back, c.ClientRectangle);
                using (var pen = new Pen(Border)) g.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
                TextRenderer.DrawText(g, c.Text, c.Font, c.ClientRectangle, Disabled, flags | TextFormatFlags.HorizontalCenter);
                return;
            }
            // check box / radio button: glyph on the left, text after it
            bool on = c is CheckBox ? ((CheckBox)c).CheckState != CheckState.Unchecked : ((RadioButton)c).Checked;
            int box = (int)(13 * c.DeviceDpi / 96f), top = (c.Height - box) / 2;
            using (var back = new SolidBrush(c.BackColor)) g.FillRectangle(back, c.ClientRectangle);
            using (var pen = new Pen(Disabled))
            using (var mark = new SolidBrush(Disabled))
            {
                if (c is RadioButton)
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.DrawEllipse(pen, 0, top, box - 1, box - 1);
                    if (on) g.FillEllipse(mark, 3, top + 3, box - 7, box - 7);
                }
                else
                {
                    g.DrawRectangle(pen, 0, top, box - 1, box - 1);
                    if (on) g.FillRectangle(mark, 3, top + 3, box - 6, box - 6);
                }
            }
            var text = new Rectangle(box + 6, 0, c.Width - box - 6, c.Height);   // no padding: the width is the system's own fit, and "..." would cut the last word
            TextRenderer.DrawText(g, c.Text, c.Font, text, Disabled, (flags & ~TextFormatFlags.EndEllipsis) | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }

        static System.Runtime.CompilerServices.ConditionalWeakTable<ListView, ImageList> CheckSets;   // new for each mode (Use)

        internal static ImageList Checks(ListView list)
        {
            return CheckSets.GetValue(list, l => CheckImages((int)(16 * l.DeviceDpi / 96f)));
        }

        // The drop-down list ignores BackColor: draw its items, and theme the box for a dark list scrollbar.
        static void Combo(ComboBox box)
        {
            box.FlatStyle = FlatStyle.Standard;   // drawn by the dark theme below, arrow included (Flat paints a light arrow)
            box.DrawMode = DrawMode.OwnerDrawFixed;
            box.ItemHeight = box.Font.Height + 4;
            box.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                bool hot = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                using (var back = new SolidBrush(hot ? Selected : Field)) e.Graphics.FillRectangle(back, e.Bounds);
                TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), box.Font, Rectangle.Inflate(e.Bounds, -3, 0), Text,
                                      TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            if (box.IsHandleCreated) DarkWindow(box.Handle, "DarkMode_CFD");
            else box.HandleCreated += (s, e) => DarkWindow(((Control)s).Handle, "DarkMode_CFD");
        }

        // The DarkMode_* themes draw a native part (the combo arrow) dark only for a window that
        // is allowed dark mode: uxtheme #133 AllowDarkModeForWindow (Windows 10 1809+).
        [DllImport("uxtheme.dll", EntryPoint = "#133")] static extern bool AllowDarkModeForWindow(IntPtr hwnd, bool allow);

        // theme: the dark one (DarkMode_X); in light mode the same window takes X.
        internal static void DarkWindow(IntPtr hwnd, string theme)
        {
            try { AllowDarkModeForWindow(hwnd, !Light); } catch (Exception) { }
            SetWindowTheme(hwnd, Light ? theme.Substring("DarkMode_".Length) : theme, null);
        }

        // Menus and status bars: dark colors through the professional renderer.
        static void Strip(ToolStrip strip)
        {
            strip.Renderer = new StripRenderer();
            Strips.Add(new WeakReference(strip));
            strip.BackColor = Panel;
            strip.ForeColor = Text;
            foreach (ToolStripItem item in strip.Items) StripItem(item);
        }

        static void StripItem(ToolStripItem item)
        {
            item.ForeColor = Text;
            var progress = item as ToolStripProgressBar;
            if (progress != null) Progress(progress.ProgressBar);
            var menu = item as ToolStripMenuItem;
            if (menu == null) return;
            menu.DropDown.BackColor = Panel;
            foreach (ToolStripItem sub in menu.DropDownItems) StripItem(sub);
        }

        // .NET Framework draws a status bar's top line in the system highlight (white): skip it.
        sealed class StripRenderer : ToolStripProfessionalRenderer
        {
            public StripRenderer() : base(new StripColors()) { RoundedEdges = false; }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                if (!(e.ToolStrip is StatusStrip)) base.OnRenderToolStripBorder(e);
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (!e.Item.Enabled) e.TextColor = Disabled;   // the default GrayText is too dark here
                else if (e.Item is ToolStripLabel && (e.Item.Tag as string) == CaptionTag) e.TextColor = Muted;   // a menu's group heading
                base.OnRenderItemText(e);
            }
        }

        sealed class StripColors : ProfessionalColorTable
        {
            public override Color MenuStripGradientBegin { get { return Panel; } }
            public override Color MenuStripGradientEnd { get { return Panel; } }
            public override Color StatusStripGradientBegin { get { return Panel; } }
            public override Color StatusStripGradientEnd { get { return Panel; } }
            public override Color ToolStripDropDownBackground { get { return Panel; } }
            public override Color ImageMarginGradientBegin { get { return Panel; } }
            public override Color ImageMarginGradientMiddle { get { return Panel; } }
            public override Color ImageMarginGradientEnd { get { return Panel; } }
            public override Color MenuBorder { get { return Border; } }
            public override Color MenuItemBorder { get { return Border; } }
            public override Color MenuItemSelected { get { return Selected; } }
            public override Color MenuItemSelectedGradientBegin { get { return Selected; } }
            public override Color MenuItemSelectedGradientEnd { get { return Selected; } }
            public override Color MenuItemPressedGradientBegin { get { return Field; } }
            public override Color MenuItemPressedGradientMiddle { get { return Field; } }
            public override Color MenuItemPressedGradientEnd { get { return Field; } }
            public override Color SeparatorDark { get { return Border; } }
            public override Color SeparatorLight { get { return Border; } }
        }

        // A tick box in a list's first column header (0 none, 1 all, 2 some), drawn by DrawHeader.
        internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListView, Func<int>> HeaderChecks = new System.Runtime.CompilerServices.ConditionalWeakTable<ListView, Func<int>>();

        public static void HeaderCheck(ListView list, Func<int> state) { HeaderChecks.Add(list, state); }

        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);

        // The header is its own window: repaint it when its tick box may have changed.
        public static void RefreshHeader(ListView list)
        {
            if (list.IsHandleCreated) InvalidateRect(SendMessage(list.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero), IntPtr.Zero, true);
        }

        // Dark column headers and rows: state image (check box) before the first column's text,
        // later columns muted, the selected line a dark highlight instead of the system's white.
        public static void DrawHeader(ListView list)
        {
            list.OwnerDraw = true;
            // The header past the last column is the native control's: theme it dark too.
            Action<ListView> header = l => DarkWindow(SendMessage(l.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero), "DarkMode_ItemsView");
            if (list.IsHandleCreated) header(list); else list.HandleCreated += (s, e) => header((ListView)s);
            // The native header past the last column stays light whatever the theme: never show it.
            Action fill = () =>
            {
                // the last one shown: drvsetup's 고급 hides columns at width 0 and reorders 판단
                var last = list.Columns.Cast<ColumnHeader>().Where(c => c.Width > 0).OrderBy(c => c.DisplayIndex).LastOrDefault();
                if (last == null) return;
                int others = list.Columns.Cast<ColumnHeader>().Where(c => c != last).Sum(c => c.Width);
                if (others + last.Width < list.ClientSize.Width) last.Width = list.ClientSize.Width - others;
            };
            list.Resize += delegate { fill(); };
            list.HandleCreated += delegate { fill(); };
            list.DrawColumnHeader += (s, e) =>
            {
                if (e.Bounds.Width <= 0) return;   // a hidden column
                using (var back = new SolidBrush(Field)) e.Graphics.FillRectangle(back, e.Bounds);
                using (var line = new Pen(Border)) e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
                using (var line = new Pen(Border)) e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                var text = Rectangle.Inflate(e.Bounds, -6, 0);
                Func<int> check;
                if (e.ColumnIndex == 0 && HeaderChecks.TryGetValue(list, out check))
                {
                    var img = Checks(list).Images[check()];
                    e.Graphics.DrawImage(img, e.Bounds.Left + 2, e.Bounds.Top + (e.Bounds.Height - img.Height) / 2);
                    text = new Rectangle(e.Bounds.Left + img.Width + 8, text.Top, text.Width - img.Width - 2, text.Height);
                }
                TextRenderer.DrawText(e.Graphics, e.Header.Text, list.Font, text, Muted,
                                      TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += (s, e) =>
            {
                var item = e.Item;
                using (var back = new SolidBrush(item.Selected ? Selected : Panel)) e.Graphics.FillRectangle(back, e.Bounds);
                var text = e.Bounds;
                var images = list.CheckBoxes ? Checks(list) : list.StateImageList;
                int state = list.CheckBoxes ? (item.Checked ? 1 : 0) : item.StateImageIndex;
                if (e.ColumnIndex == 0 && images != null && state >= 0)
                {
                    var img = images.Images[state];
                    e.Graphics.DrawImage(img, text.Left + 2, text.Top + (text.Height - img.Height) / 2);
                    text = new Rectangle(text.Left + img.Width + 4, text.Top, text.Width - img.Width - 4, text.Height);
                }
                // A row's own color (a status) wins; else the first column is text, the rest muted.
                var color = item.ForeColor != list.ForeColor ? item.ForeColor : e.ColumnIndex == 0 ? Text : Muted;
                var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;
                var font = item.Font ?? list.Font;
                var lines = e.SubItem.Text.Split('\n');   // a second line (the device list's versions) goes under the first, muted
                text = Rectangle.Inflate(text, -3, 0);
                if (lines.Length == 1) { TextRenderer.DrawText(e.Graphics, lines[0], font, text, color, flags); return; }
                int half = text.Height / 2;
                TextRenderer.DrawText(e.Graphics, lines[0], font, new Rectangle(text.Left, text.Top, text.Width, half), color, flags);
                TextRenderer.DrawText(e.Graphics, lines[1], font, new Rectangle(text.Left, text.Top + half, text.Width, text.Height - half), Muted, flags);
            };
        }
    
        // Native menus (text box right-click), tooltips and edit boxes follow the app's mode:
        // force it to the theme's (3 = ForceLight). uxtheme #135 SetPreferredAppMode (Windows 10 1903+; on 1809 the same
        // ordinal is AllowDarkModeForApp, where 2 = true); older Windows has neither, so ignore.
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();

        public static void AppMode()
        {
            try { SetPreferredAppMode(Light ? 3 : 2 /* ForceDark */); FlushMenuThemes(); } catch (Exception) { }
        }

        // A message box in the theme (the system one stays light). Buttons: OK, OKCancel, YesNo;
        // the first is the accent, defaultButton picks which has the focus.
        public static DialogResult Message(IWin32Window owner, string text, string caption, MessageBoxButtons buttons = MessageBoxButtons.OK,
                                           MessageBoxIcon icon = MessageBoxIcon.None, MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1,
                                           string yes = null, string no = null)
        {
            var ownerForm = owner as Control;
            float k = (ownerForm != null ? ownerForm.DeviceDpi : 96) / 96f;
            using (var f = new Form
            {
                Text = Titled(caption), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = owner != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen, Font = SystemFonts.MessageBoxFont,
            })
            {
                var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill, Padding = new Padding((int)(16 * k)) };
                Icon sys = icon == MessageBoxIcon.Warning ? SystemIcons.Warning : icon == MessageBoxIcon.Error ? SystemIcons.Error
                         : icon == MessageBoxIcon.Question ? SystemIcons.Question : icon == MessageBoxIcon.Information ? SystemIcons.Information : null;
                if (sys != null) grid.Controls.Add(new PictureBox { Image = sys.ToBitmap(), SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, 0, (int)(12 * k), 0) }, 0, 0);
                grid.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size((int)(460 * k), 0), Margin = new Padding(0, 4, 0, 0) }, 1, 0);
                var results = buttons == MessageBoxButtons.YesNo ? new[] { DialogResult.Yes, DialogResult.No }
                            : buttons == MessageBoxButtons.YesNoCancel ? new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel }
                            : buttons == MessageBoxButtons.OKCancel ? new[] { DialogResult.OK, DialogResult.Cancel } : new[] { DialogResult.OK };
                // yes/no: the action's own words ("설치", "취소") in place of 예/확인 and 아니요/취소
                var labels = buttons == MessageBoxButtons.YesNo || buttons == MessageBoxButtons.YesNoCancel ? new[] { yes ?? Lang.T("예"), no ?? Lang.T("아니요"), Lang.T("취소") } : new[] { yes ?? Lang.T("확인"), no ?? Lang.T("취소") };
                var made = results.Select((r, i) => new Button { Text = labels[i], DialogResult = r }).ToArray();
                var bar = ButtonBar(k, made);
                f.Controls.Add(grid);
                f.Controls.Add(bar);
                // Sized to the text, the buttons on a bar along the bottom (as the other dialogs).
                Size g = grid.GetPreferredSize(Size.Empty), b = bar.GetPreferredSize(Size.Empty);
                f.ClientSize = new Size(Math.Max(Math.Max(g.Width, b.Width), (int)(300 * k)), g.Height + b.Height);
                f.AcceptButton = made[0];
                f.CancelButton = made[made.Length - 1];
                int focus = defaultButton == MessageBoxDefaultButton.Button2 && made.Length > 1 ? 1 : 0;
                f.Shown += delegate { made[focus].Focus(); };
                if (icon == MessageBoxIcon.Warning || icon == MessageBoxIcon.Error) System.Media.SystemSounds.Exclamation.Play();
                Apply(f);
                return f.ShowDialog(owner);
            }
        }

        // The program's license and those of what it carries, opened from a menu or the settings.
        public static void About(Control owner)
        {
            float k = owner.DeviceDpi / 96f;
            using (var f = new Form
            {
                Text = Titled(Lang.T("정보 및 라이선스")), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent,
                Font = SystemFonts.MessageBoxFont, ClientSize = new Size((int)(680 * k), (int)(560 * k)), MinimumSize = new Size((int)(480 * k), (int)(400 * k)),
            })
            {
                var grid = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding((int)(16 * k)) };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var version = (System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(Dark).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
                foreach (var line in new[] { "PackLoom " + (version == null ? "" : version.InformationalVersion), "Copyright (C) 2026 Zerojinny", Lang.T("자유 소프트웨어입니다. GNU GPL 버전 3 또는 그 이후 버전의 조건으로 쓰고, 고치고, 다시 배포할 수 있습니다. 아무 보증도 하지 않습니다."),
                                             Lang.T("소스 코드: ") + "https://github.com/Zerojinny/PackLoom",
                                             Lang.T("함께 쓴 프로젝트: Snappy Driver Installer Origin (GPL 3 이상), 7-Zip (LGPL, 일부는 unRAR 제한과 BSD), zlib의 puff (drvsetupxp만, zlib 라이선스)")
                                                 + (typeof(Dark).Assembly.GetManifestResourceInfo("wimlib.txt") == null ? "" : Lang.T(", wimlib (LGPL 2.1 이상 또는 GPL 3 이상)")) })
                {
                    grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    grid.Controls.Add(new Label { Text = line, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, (int)(8 * k)) });
                }
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var text = new TextBox
                {
                    Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Margin = new Padding(0), AccessibleName = Lang.T("정보 및 라이선스"),
                    Text = ResourceText("LICENSE") + "\r\n\r\n" + ResourceText("License.txt")
                           + string.Concat(new[] { "wimlib.txt", "wimlib_LGPL.txt", "wimlib_libdivsufsort-lite.txt" }
                               .Where(n => typeof(Dark).Assembly.GetManifestResourceInfo(n) != null).Select(n => "\r\n\r\n" + ResourceText(n))),
                };
                grid.Controls.Add(text);
                var close = new Button { Text = Lang.T("닫기"), DialogResult = DialogResult.OK };
                f.Controls.Add(grid);
                f.Controls.Add(ButtonBar(k, close));
                f.AcceptButton = f.CancelButton = close;
                f.Shown += delegate { text.Select(0, 0); close.Focus(); };
                Apply(f);
                f.ShowDialog(owner);
            }
        }

        static string ResourceText(string name)
        {
            using (var s = typeof(Dark).Assembly.GetManifestResourceStream(name))
            using (var r = new System.IO.StreamReader(s)) return r.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        // Every dialog's title bar carries the program name; callers that pass a window's Text already have it.
        static string Titled(string caption)
        {
            if (string.IsNullOrEmpty(caption)) return "PackLoom";
            return caption.StartsWith("PackLoom") ? caption : "PackLoom - " + caption;
        }

        // One line of text in the theme; null when cancelled or left empty.
        // problem (optional): what is wrong with the text typed, shown under the box; null = fine.
        public static string Ask(Control owner, string caption, string prompt, string initial, Func<string, string> problem = null)
        {
            float k = owner.DeviceDpi / 96f;
            using (var f = new Form
            {
                Text = Titled(caption), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, Font = SystemFonts.MessageBoxFont,
            })
            {
                var box = new TextBox { Text = initial, Width = (int)(380 * k), Margin = new Padding(0, 6, 0, 0) };
                var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding((int)(16 * k)) };
                grid.Controls.Add(new Label { Text = prompt, AutoSize = true, MaximumSize = new Size(box.Width, 0) }, 0, 0);
                grid.Controls.Add(box, 0, 1);
                var error = ErrorLabel(box.Width);
                grid.Controls.Add(error, 0, 2);
                Require(f, () =>
                {
                    string p = problem == null ? null : problem(box.Text.Trim());
                    return p == null ? null : Tuple.Create(error, (Control)box, p);
                });
                var ok = new Button { Text = Lang.T("확인"), DialogResult = DialogResult.OK };
                var cancel = new Button { Text = Lang.T("취소"), DialogResult = DialogResult.Cancel };
                var bar = ButtonBar(k, ok, cancel);
                f.Controls.Add(grid);
                f.Controls.Add(bar);
                Size g = grid.GetPreferredSize(Size.Empty), b = bar.GetPreferredSize(Size.Empty);
                f.ClientSize = new Size(Math.Max(g.Width, b.Width), g.Height + b.Height);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                Apply(f);
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                var text = box.Text.Trim();
                return text.Length == 0 ? null : text;
            }
        }

        // What is wrong with a dialog's field, in red under it: hidden until Require shows it.
        public static Label ErrorLabel(int width)
        {
            return new Label { AutoSize = true, MaximumSize = new Size(width, 0), Anchor = AnchorStyles.Left, ForeColor = Bad, Visible = false };
        }

        // OK closes the dialog only when check finds nothing wrong (null); else its label says what is wrong with
        // its field, the field gets the focus and the dialog grows by that line.
        public static void Require(Form dlg, Func<Tuple<Label, Control, string>> check)
        {
            Tuple<Label, Control, string> shown = null;
            int grown = 0;
            dlg.FormClosing += (s, e) =>
            {
                if (dlg.DialogResult != DialogResult.OK) return;
                var bad = check();
                if (shown != null)
                {
                    shown.Item1.Visible = false;
                    shown.Item2.AccessibleDescription = null;
                    dlg.Height -= grown;
                }
                shown = bad;
                if (bad == null) return;
                e.Cancel = true;
                bad.Item1.Text = bad.Item3;
                bad.Item1.Visible = true;
                bad.Item2.AccessibleDescription = bad.Item3;
                grown = bad.Item1.GetPreferredSize(bad.Item1.MaximumSize).Height + bad.Item1.Margin.Vertical;
                dlg.Height += grown;
                bad.Item2.Focus();
                if (bad.Item2 is TextBoxBase) ((TextBoxBase)bad.Item2).SelectAll();
            };
        }

        // The Explorer folder picker (dark with Windows' dark mode); FolderBrowserDialog in .NET
        // Framework is the old tree dialog that stays light. Null when cancelled.
        public static string PickFolder(IWin32Window owner, string title, string start)
        {
            var dlg = (IFileDialog)new FileOpenDialogCom();
            try
            {
                uint options;
                dlg.GetOptions(out options);
                dlg.SetOptions(options | 0x20 /* PICKFOLDERS */ | 0x40 /* FORCEFILESYSTEM */ | 0x800 /* PATHMUSTEXIST */);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                IShellItem folder;
                if (!string.IsNullOrEmpty(start) && System.IO.Directory.Exists(start)
                    && SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out folder) == 0)
                    dlg.SetFolder(folder);
                if (dlg.Show(owner != null ? owner.Handle : IntPtr.Zero) != 0) return null;   // cancelled
                IShellItem result;
                dlg.GetResult(out result);
                string path;
                result.GetDisplayName(0x80058000 /* SIGDN_FILESYSPATH */, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(dlg); }
        }

        // The same picker with several folders allowed (Ctrl/Shift+click). Null when cancelled.
        public static string[] PickFolders(IWin32Window owner, string title, string start)
        {
            var dlg = (IFileOpenDialog)new FileOpenDialogCom();
            try
            {
                uint options;
                dlg.GetOptions(out options);
                dlg.SetOptions(options | 0x20 /* PICKFOLDERS */ | 0x40 /* FORCEFILESYSTEM */ | 0x200 /* ALLOWMULTISELECT */ | 0x800 /* PATHMUSTEXIST */);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                IShellItem folder;
                if (!string.IsNullOrEmpty(start) && System.IO.Directory.Exists(start)
                    && SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out folder) == 0)
                    dlg.SetFolder(folder);
                if (dlg.Show(owner != null ? owner.Handle : IntPtr.Zero) != 0) return null;   // cancelled
                IShellItemArray items;
                dlg.GetResults(out items);
                uint count;
                items.GetCount(out count);
                var paths = new string[count];
                for (uint i = 0; i < count; i++)
                {
                    IShellItem item;
                    items.GetItemAt(i, out item);
                    item.GetDisplayName(0x80058000 /* SIGDN_FILESYSPATH */, out paths[i]);
                }
                return paths;
            }
            finally { Marshal.ReleaseComObject(dlg); }
        }

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogCom { }

        // IFileDialog's slots again (COM interop doesn't inherit them), then IFileOpenDialog's own.
        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint count, IntPtr specs);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
            void AddPlace(IShellItem item, int place);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
            void GetResults(out IShellItemArray items);
            void GetSelectedItems(out IShellItemArray items);
        }

        [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray
        {
            void BindToHandler(IntPtr bc, ref Guid handler, ref Guid riid, out IntPtr ppv);
            void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
            void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
            void GetAttributes(int attribFlags, uint mask, out uint attributes);
            void GetCount(out uint count);
            void GetItemAt(uint index, out IShellItem item);
            void EnumItems(out IntPtr enumShellItems);
        }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint count, IntPtr specs);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr bc, ref Guid handler, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attributes);
            void Compare(IShellItem other, uint hint, out int order);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem item);
    }

    // A CheckedListBox whose items (box and text) are drawn for the dark theme; the base class
    // draws the system's light check glyph whatever the colors.
    // A line of a window's left list (Dark.NavList).
    sealed class NavItem
    {
        public string Key, Text, Count; public bool Warn;
    }

    sealed class DarkCheckedListBox : CheckedListBox
    {
        internal static ImageList Checks;   // dropped by Dark.Use: drawn in the mode's colors

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            if (Checks == null) Checks = Dark.CheckImages((int)(16 * DeviceDpi / 96f));
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var back = new SolidBrush(selected ? Dark.Selected : BackColor)) e.Graphics.FillRectangle(back, e.Bounds);
            var img = Checks.Images[GetItemChecked(e.Index) ? 1 : 0];
            e.Graphics.DrawImage(img, e.Bounds.Left + 1, e.Bounds.Top + (e.Bounds.Height - img.Height) / 2);
            var text = new Rectangle(e.Bounds.Left + img.Width + 4, e.Bounds.Top, e.Bounds.Width - img.Width - 4, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text, Dark.Text,
                                  TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}