using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

namespace DrvInstaller
{
    // drvinst's dark look (UI 시안 B), used by every window: flat controls on near-black panels, one amber
    // accent for the main actions and ticks, Windows' dark scrollbars and title bar.
    static class Dark
    {
        public static readonly Color Back = Color.FromArgb(0x0E, 0x10, 0x13), Panel = Color.FromArgb(0x15, 0x18, 0x1C), Field = Color.FromArgb(0x1C, 0x20, 0x26),
            Border = Color.FromArgb(0x2A, 0x30, 0x38), Border2 = Color.FromArgb(0x6B, 0x74, 0x80), Text = Color.FromArgb(0xE6, 0xE9, 0xED),
            Muted = Color.FromArgb(0x9A, 0xA4, 0xAF), Accent = Color.FromArgb(0xE8, 0xA3, 0x3D), OnAccent = Color.FromArgb(0x1A, 0x12, 0x05),
            Good = Color.FromArgb(0x7F, 0xD1, 0xA8), Selected = Color.FromArgb(0x2B, 0x34, 0x40),
            Bad = Color.FromArgb(0xFF, 0x8A, 0x7A), Info = Color.FromArgb(0x7A, 0xA7, 0xFF);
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

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static void TitleBar(Form f)
        {
            int on = 1;
            try { DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch (Exception) { }   // DWMWA_USE_IMMERSIVE_DARK_MODE; older Windows keeps a light bar
        }

        // Colors every control under root by its kind; buttons tagged AccentTag get the accent.
        public static void Apply(Control root)
        {
            // BackColor and ForeColor are ambient: set on the form (and the panels set by the
            // caller), children inherit them; explicit label colors (muted, good) stay.
            var form = root as Form;
            if (form != null)
            {
                form.BackColor = Back; form.ForeColor = Text;
                if (form.IsHandleCreated) TitleBar(form); else form.HandleCreated += (s, e) => TitleBar((Form)s);
            }
            var strip = root as ToolStrip;
            if (strip != null) { Strip(strip); return; }
            var b = root as Button;
            if (b != null)
            {
                bool accent = AccentTag.Equals(b.Tag);
                b.FlatStyle = FlatStyle.Flat;
                b.BackColor = accent ? Accent : Field;
                b.ForeColor = accent ? OnAccent : Text;
                b.FlatAppearance.BorderColor = accent ? Accent : Border;
                b.FlatAppearance.MouseOverBackColor = accent ? ControlPaint.Light(Accent, .2f) : Border;
                if (accent) b.Font = new Font(b.Font, FontStyle.Bold);
                b.Padding = new Padding(4, 1, 4, 1);
            }
            else if (root is TextBox || root is ComboBox || root is ListBox || root is ListView)
            {
                root.BackColor = root is ListView || root is ListBox ? Panel : Field;
                root.ForeColor = Text;   // not ambient for these
                if (root is TextBox) ((TextBox)root).BorderStyle = BorderStyle.FixedSingle;
                if (root is ComboBox) Combo((ComboBox)root);
                if (root is ListBox) ((ListBox)root).BorderStyle = BorderStyle.None;
                if (root is ListView) ((ListView)root).BorderStyle = BorderStyle.None;
                if (root is TextBox || root is ListBox || root is ListView)
                {
                    // Edit boxes take the dark text-field theme (a read-only one ignores ForeColor otherwise).
                    string theme = root is TextBox ? "DarkMode_CFD" : "DarkMode_Explorer";
                    if (root.IsHandleCreated) SetWindowTheme(root.Handle, theme, null);
                    else root.HandleCreated += (s, e) => SetWindowTheme(((Control)s).Handle, theme, null);
                }
            }
            else if (root is ButtonBase) { ((ButtonBase)root).FlatStyle = FlatStyle.Flat; ((ButtonBase)root).FlatAppearance.BorderColor = Border2; }   // check and radio boxes

            foreach (Control c in root.Controls) Apply(c);
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListView, ImageList> CheckSets = new System.Runtime.CompilerServices.ConditionalWeakTable<ListView, ImageList>();

        static ImageList Checks(ListView list)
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
            if (box.IsHandleCreated) SetWindowTheme(box.Handle, "DarkMode_CFD", null);
            else box.HandleCreated += (s, e) => SetWindowTheme(((Control)s).Handle, "DarkMode_CFD", null);
        }

        // Menus and status bars: dark colors through the professional renderer.
        static void Strip(ToolStrip strip)
        {
            strip.Renderer = new StripRenderer();
            strip.BackColor = Panel;
            strip.ForeColor = Text;
            foreach (ToolStripItem item in strip.Items) StripItem(item);
        }

        static void StripItem(ToolStripItem item)
        {
            item.ForeColor = Text;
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

        // Dark column headers and rows: state image (check box) before the first column's text,
        // later columns muted, the selected line a dark highlight instead of the system's white.
        public static void DrawHeader(ListView list)
        {
            list.OwnerDraw = true;
            // The header past the last column is the native control's: theme it dark too.
            Action<ListView> header = l => SetWindowTheme(SendMessage(l.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero), "DarkMode_ItemsView", null);
            if (list.IsHandleCreated) header(list); else list.HandleCreated += (s, e) => header((ListView)s);
            // The native header past the last column stays light whatever the theme: never show it.
            Action fill = () =>
            {
                if (list.Columns.Count == 0) return;
                var last = list.Columns[list.Columns.Count - 1];
                int others = list.Columns.Cast<ColumnHeader>().Where(c => c != last).Sum(c => c.Width);
                if (others + last.Width < list.ClientSize.Width) last.Width = list.ClientSize.Width - others;
            };
            list.Resize += delegate { fill(); };
            list.HandleCreated += delegate { fill(); };
            list.DrawColumnHeader += (s, e) =>
            {
                using (var back = new SolidBrush(Field)) e.Graphics.FillRectangle(back, e.Bounds);
                using (var line = new Pen(Border)) e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
                using (var line = new Pen(Border)) e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, list.Font, Rectangle.Inflate(e.Bounds, -6, 0), Muted,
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
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, item.Font ?? list.Font, Rectangle.Inflate(text, -3, 0), color,
                                      TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
            };
        }
    }
}
