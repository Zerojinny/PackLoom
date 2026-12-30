using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DrvInstaller
{
    // A control that paints itself from Dark's palette (UI 시안 B): Dark.Apply leaves it alone
    // (its children are themed) and a theme switch only repaints it.
    interface IOwnPaint { }

    // The pack window's pieces drawn as UI 시안 B draws them: rounded buttons and segments, a search
    // box, the class list with progress tracks, tables with lines between rows. Sizes are the mock's px.
    static class Wb
    {
        public static float K(Control c) { return c.DeviceDpi / 96f; }

        // The mock's px as a font of the control's family (points at 96 dpi; WinForms scales them).
        public static Font Ui(Control c, float px, FontStyle style = FontStyle.Regular) { return new Font(c.Font.FontFamily, px * .75f, style); }
        public static Font Mono(float px) { return new Font("Consolas", px * .75f); }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var path = new GraphicsPath();
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // A rounded box: fill (Empty: none) and a border (Empty: none), dashed or not.
        public static void Box(Graphics g, Rectangle r, float radius, Color fill, Color border, float width = 1, bool dashed = false)
        {
            var mode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rf = new RectangleF(r.Left + width / 2, r.Top + width / 2, r.Width - width - .5f, r.Height - width - .5f);
            using (var path = Round(rf, radius))
            {
                if (!fill.IsEmpty) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!border.IsEmpty) using (var p = new Pen(border, width) { DashStyle = dashed ? DashStyle.Dash : DashStyle.Solid }) g.DrawPath(p, path);
            }
            g.SmoothingMode = mode;
        }

        // 1 px lines on a region's edges, the mock's borders between the bars and panels.
        public static void Edges(Control c, AnchorStyles sides)
        {
            c.Paint += (s, e) =>
            {
                using (var pen = new Pen(Dark.Line))
                {
                    var r = c.ClientRectangle;
                    if ((sides & AnchorStyles.Top) != 0) e.Graphics.DrawLine(pen, 0, 0, r.Width, 0);
                    if ((sides & AnchorStyles.Bottom) != 0) e.Graphics.DrawLine(pen, 0, r.Height - 1, r.Width, r.Height - 1);
                    if ((sides & AnchorStyles.Left) != 0) e.Graphics.DrawLine(pen, 0, 0, 0, r.Height);
                    if ((sides & AnchorStyles.Right) != 0) e.Graphics.DrawLine(pen, r.Width - 1, 0, r.Width - 1, r.Height);
                }
            };
        }

        public static void Sun(Graphics g, Rectangle r, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f, u = r.Width / 24f;
            using (var pen = new Pen(color, 2 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawEllipse(pen, cx - 4 * u, cy - 4 * u, 8 * u, 8 * u);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    g.DrawLine(pen, cx + (float)Math.Cos(a) * 8 * u, cy + (float)Math.Sin(a) * 8 * u, cx + (float)Math.Cos(a) * 10 * u, cy + (float)Math.Sin(a) * 10 * u);
                }
            }
        }

        // A filled crescent: a disc with a bite out of its upper right.
        public static void Moon(Graphics g, Rectangle r, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float u = r.Width / 24f;
            using (var disc = new GraphicsPath())
            using (var bite = new GraphicsPath())
            using (var b = new SolidBrush(color))
            {
                disc.AddEllipse(r.Left + 3 * u, r.Top + 3 * u, 18 * u, 18 * u);
                bite.AddEllipse(r.Left + 9 * u, r.Top - 1 * u, 14 * u, 14 * u);
                using (var moon = new Region(disc))
                {
                    moon.Exclude(bite);
                    g.FillRegion(b, moon);
                }
            }
        }

        public static void Magnifier(Graphics g, Rectangle r, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float u = r.Width / 24f;
            using (var pen = new Pen(color, 2 * u) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawEllipse(pen, r.Left + 4 * u, r.Top + 4 * u, 14 * u, 14 * u);
                g.DrawLine(pen, r.Left + 16.5f * u, r.Top + 16.5f * u, r.Left + 20 * u, r.Top + 20 * u);
            }
        }

        // ---- the class list (an owner-drawn ListBox of NavItem) ----

        // An item: name and mono count on a line, a 3 px track under them filled by ticked/total;
        // the picked one on a rounded NavOn background.
        public static ListBox NavList(float k)
        {
            var nav = new ListBox { DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, Dock = DockStyle.Fill, ItemHeight = (int)(46 * k), BorderStyle = BorderStyle.None };
            int hot = -1;
            nav.MouseMove += (s, e) =>
            {
                int at = nav.IndexFromPoint(e.Location);
                if (at == hot) return;
                if (hot >= 0 && hot < nav.Items.Count) nav.Invalidate(nav.GetItemRectangle(hot));
                hot = at;
                if (hot >= 0) nav.Invalidate(nav.GetItemRectangle(hot));
            };
            nav.MouseLeave += delegate { if (hot >= 0 && hot < nav.Items.Count) nav.Invalidate(nav.GetItemRectangle(hot)); hot = -1; };
            nav.DrawItem += (s, e) =>
            {
                using (var back = new SolidBrush(nav.BackColor)) e.Graphics.FillRectangle(back, e.Bounds);
                if (e.Index < 0 || e.Index >= nav.Items.Count) return;
                var item = (NavItem)nav.Items[e.Index];
                float kk = K(nav);
                bool selected = (e.State & DrawItemState.Selected) != 0;
                var box = new Rectangle(e.Bounds.Left, e.Bounds.Top + (int)(1 * kk), e.Bounds.Width, e.Bounds.Height - (int)(2 * kk));
                if (selected || e.Index == hot) Box(e.Graphics, box, 7 * kk, Dark.NavOn, Color.Empty);
                if (selected && nav.Focused && (e.State & DrawItemState.NoFocusRect) == 0) Box(e.Graphics, box, 7 * kk, Color.Empty, Dark.Accent, 1.5f * kk);
                int pad = (int)(8 * kk);
                var line = new Rectangle(box.Left + pad, box.Top + pad, box.Width - 2 * pad, (int)(18 * kk));
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
                using (var mono = Mono(12))
                {
                    int countWidth = TextRenderer.MeasureText(e.Graphics, item.Count ?? "", mono, Size.Empty, TextFormatFlags.NoPadding).Width;
                    TextRenderer.DrawText(e.Graphics, item.Count, mono, line, item.Warn ? Dark.Bad : Dark.Muted, flags | TextFormatFlags.Right | TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(e.Graphics, item.Text, nav.Font, new Rectangle(line.Left, line.Top, line.Width - countWidth - pad, line.Height), Dark.Text, flags | TextFormatFlags.Left | TextFormatFlags.NoPadding);
                }
                double share = -1;
                var parts = (item.Count ?? "").Split('/');
                double done, total;
                if (parts.Length == 2 && double.TryParse(parts[0], System.Globalization.NumberStyles.AllowThousands, null, out done)
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.AllowThousands, null, out total) && total > 0)
                    share = Math.Min(1, done / total);
                if (share < 0) return;
                int h = Math.Max(2, (int)(3 * kk));
                var track = new Rectangle(line.Left, line.Bottom + (int)(6 * kk), line.Width, h);
                Box(e.Graphics, track, h / 2f, Dark.Track, Color.Empty, 0);
                if (share > 0) Box(e.Graphics, new Rectangle(track.Left, track.Top, Math.Max(h, (int)(track.Width * share)), h), h / 2f, Dark.Accent, Color.Empty, 0);
            };
            return nav;
        }

        // ---- tables ----

        public const char BadgeSep = '\x1F';   // "AMD Radeon RX 6600\x1F직접 바꿈": the name, then a warning badge

        sealed class TableLook { public int[] Mono, Dim; public int Hot = -1; public Action Fill; public Func<ListViewItem, int, Color[]> Pill; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListView, TableLook> Looks = new System.Runtime.CompilerServices.ConditionalWeakTable<ListView, TableLook>();

        // A list as the mock's table: rows 40 px apart with a line under each, a 12 px muted header on the
        // panel color, mono columns (INF, version), dim columns in the second text color, the selected row
        // RowSel with a 2 px accent mark, the hovered one NavOn. An unticked row is all second text; a bold
        // row (a class header of the INF list) is the panel color. Check boxes: the state images, or the
        // header's (Dark.HeaderCheck).
        // shares: each column's part of the width (the mock's percentages), kept as the list resizes.
        // widths (optional): the columns' widths for the room there is, in place of shares. Nothing else may set them on Resize (below).
        // pills (optional): a cell's { back, text } colors to draw it as a rounded label (a status), or of its badge; null: plain.
        public static void Table(ListView list, int[] mono, int[] dim, float[] shares, Func<ListViewItem, int, Color[]> pills = null, Func<int, int[]> widths = null)
        {
            var look = new TableLook { Mono = mono, Dim = dim, Pill = pills };
            Looks.Add(list, look);
            list.OwnerDraw = true;
            list.BorderStyle = BorderStyle.None;
            list.SmallImageList = new ImageList { ImageSize = new Size(1, (int)(40 * K(list))) };   // the row height
            Action<ListView> header = l => Dark.DarkWindow(Dark.SendMessage(l.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero), "DarkMode_ItemsView");
            if (list.IsHandleCreated) header(list); else list.HandleCreated += (s, e) => header((ListView)s);
            // The native header past the last column stays light whatever the theme: never show it.
            if (widths == null) widths = room =>
            {
                var w = shares.Select(s => (int)(room * s)).ToArray();
                w[w.Length - 1] = room - w.Take(w.Length - 1).Sum();
                return w;
            };
            // A width can bring or drop a scroll bar, and the list then sends Resize from inside the setting of it. Answering that one
            // too set widths within widths without end: the window froze in the middle of an install (v0.9.7 to v0.9.11).
            bool filling = false;
            Action fill = () =>
            {
                if (filling) return;
                filling = true;
                try
                {
                    for (int n = 0; n < 3; n++)   // again when a scroll bar changed the room meanwhile
                    {
                        int room = list.ClientSize.Width - 1;   // a list exactly full keeps a horizontal scroll bar it once needed
                        if (room <= 0) return;
                        var w = widths(room);
                        if (w.Length != list.Columns.Count) return;
                        foreach (int i in Enumerable.Range(0, w.Length).OrderBy(i => w[i] - list.Columns[i].Width).ToList())   // the shrinking ones first: never wider than the list on the way
                            if (list.Columns[i].Width != w[i]) list.Columns[i].Width = w[i];
                        if (list.ClientSize.Width - 1 == room) return;
                    }
                }
                finally { filling = false; }
            };
            look.Fill = fill;
            list.Resize += delegate { fill(); };
            list.HandleCreated += delegate { fill(); };
            if (list.CheckBoxes) list.MouseDown += (s, e) =>
            {   // the part of the drawn box the list itself doesn't take for its check box
                var hit = list.HitTest(e.Location);
                if (e.Button == MouseButtons.Left && hit.Location != ListViewHitTestLocations.StateImage && OnCheck(list, hit.Item, e.X))
                    hit.Item.Checked = !hit.Item.Checked;
            };
            int hotCol = -1;
            list.MouseMove += (s, e) =>
            {
                // The row comes from the row height, not HitTest: while a tooltip is up the list counts the rows the tip covers as its own row.
                int at = RowAt(list, e.Y);
                var hit = list.HitTest(e.Location);
                int col = at < 0 || hit.Item == null || hit.SubItem == null ? -1 : hit.Item.SubItems.IndexOf(hit.SubItem);
                if (at != look.Hot || col != hotCol) PopTip(list);   // the row's tooltip goes away as soon as the mouse leaves the cell
                hotCol = col;
                if (at == look.Hot) return;
                Repaint(list, look.Hot);
                look.Hot = at;
                Repaint(list, at);
            };
            list.MouseLeave += delegate { hotCol = -1; PopTip(list); Repaint(list, look.Hot); look.Hot = -1; };
            list.DrawColumnHeader += (s, e) =>
            {
                if (e.Bounds.Width <= 0) return;
                float k = K(list);
                using (var back = new SolidBrush(Dark.Panel)) e.Graphics.FillRectangle(back, e.Bounds);
                using (var pen = new Pen(Dark.Line)) e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                var text = new Rectangle(e.Bounds.Left + (int)(12 * k), e.Bounds.Top, e.Bounds.Width - (int)(16 * k), e.Bounds.Height);
                Func<int> check;
                if (e.ColumnIndex == 0 && Dark.HeaderChecks.TryGetValue(list, out check))
                {
                    var img = Dark.Checks(list).Images[check()];
                    e.Graphics.DrawImage(img, e.Bounds.Left + (int)(8 * k), e.Bounds.Top + (e.Bounds.Height - img.Height) / 2);
                    text = new Rectangle(e.Bounds.Left + (int)(8 * k) + img.Width + (int)(12 * k), text.Top, text.Right - e.Bounds.Left - img.Width - (int)(20 * k), text.Height);
                }
                using (var font = Ui(list, 12))
                    TextRenderer.DrawText(e.Graphics, e.Header.Text, font, text, Dark.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            };
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += (s, e) =>
            {
                float k = K(list);
                var item = e.Item;
                bool group = item.Font != null && item.Font.Bold;
                if (group && e.ColumnIndex > 0) return;   // a group row (a device class) is drawn whole by its first cell
                var bounds = group ? new Rectangle(e.Bounds.Left, e.Bounds.Top, Math.Max(e.Bounds.Width, list.ClientSize.Width - e.Bounds.Left), e.Bounds.Height) : e.Bounds;
                bool sel = item.Selected, marked = item.BackColor != list.BackColor;   // marked: the device being installed
                var back = sel ? Dark.RowSel : marked ? item.BackColor : item.Index == look.Hot ? Dark.NavOn : group ? Dark.Panel : list.BackColor;
                using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, bounds);
                using (var pen = new Pen(Dark.Line)) e.Graphics.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
                // IndentCount moves the first cell, check box too: in units of the row-height image list's width (1 px), where
                // the ListView itself moves its check box, so the click still lands on it (the device rows under a class row).
                int indent = e.ColumnIndex == 0 && list.SmallImageList != null ? item.IndentCount * list.SmallImageList.ImageSize.Width : 0;
                var text = new Rectangle(bounds.Left + indent + (int)(12 * k), bounds.Top, bounds.Width - indent - (int)(16 * k), bounds.Height - 1);
                var images = list.CheckBoxes ? Dark.Checks(list) : list.StateImageList;
                int state = list.CheckBoxes ? (item.Checked ? 1 : 0) : item.StateImageIndex;
                if (e.ColumnIndex == 0)
                {
                    if (images != null && state >= 0)
                    {
                        var img = images.Images[state];
                        int left = bounds.Left + indent;
                        e.Graphics.DrawImage(img, left + (int)(8 * k), bounds.Top + (bounds.Height - img.Height) / 2);
                        text = new Rectangle(left + (int)(8 * k) + img.Width + (int)(12 * k), text.Top, text.Right - left - img.Width - (int)(20 * k), text.Height);
                    }
                    if (marked) using (var mark = new SolidBrush(Dark.Accent)) e.Graphics.FillRectangle(mark, bounds.Left, bounds.Top, (int)(5 * k), bounds.Height - 1);
                    if (sel) using (var mark = new SolidBrush(Dark.Accent)) e.Graphics.FillRectangle(mark, text.Left - (int)(6 * k), bounds.Top, Math.Max(2, (int)(2 * k)), bounds.Height - 1);
                }
                bool unticked = list.CheckBoxes ? !item.Checked : item.StateImageIndex == 0;
                var color = item.ForeColor != list.ForeColor ? item.ForeColor   // a status (a device without a driver)
                          : unticked && !group ? Dark.Text2
                          : look.Dim.Contains(e.ColumnIndex) ? Dark.Text2 : Dark.Text;
                var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                string value = e.SubItem.Text;
                string badge = null;
                int cut = value.IndexOf(BadgeSep);
                if (cut >= 0) { badge = value.Substring(cut + 1); value = value.Substring(0, cut); }
                int nl = value.IndexOf('\n');
                if (nl >= 0)
                {   // a second line, small mono and muted (the install window: INF · versions); the row must be tall enough
                    int half = text.Height / 2, gap = (int)(4 * k);
                    using (var small = Mono(11)) TextRenderer.DrawText(e.Graphics, value.Substring(nl + 1), small, new Rectangle(text.Left, text.Top + half, text.Width, half - gap), Dark.Muted, flags);
                    value = value.Substring(0, nl);
                    text = new Rectangle(text.Left, text.Top + gap, text.Width, half - gap);
                }
                Font own = null;
                try
                {
                    var font = group ? item.Font : look.Mono.Contains(e.ColumnIndex) ? (own = Mono(12)) : list.Font;
                    var pc = look.Pill == null ? null : look.Pill(item, e.ColumnIndex);
                    if (badge == null && pc != null && value.Length > 0)
                        using (var small = Ui(list, 12, FontStyle.Bold))
                        {
                            int w = Math.Min(text.Width, TextRenderer.MeasureText(e.Graphics, value, small, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(16 * k));
                            var box = new Rectangle(text.Left, text.Top + (text.Height - (int)(22 * k)) / 2, w, (int)(22 * k));
                            Box(e.Graphics, box, 5 * k, pc[0], Color.Empty, 0);
                            TextRenderer.DrawText(e.Graphics, value, small, Rectangle.Inflate(box, -(int)(8 * k), 0), pc[1], flags);
                            return;
                        }
                    if (badge == null) { TextRenderer.DrawText(e.Graphics, value, font, text, color, flags); return; }
                    using (var small = Ui(list, 11))
                    {
                        int bw = TextRenderer.MeasureText(e.Graphics, badge, small, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(12 * k);
                        int nw = Math.Min(TextRenderer.MeasureText(e.Graphics, value, font, Size.Empty, TextFormatFlags.NoPadding).Width, text.Width - bw - (int)(6 * k));
                        TextRenderer.DrawText(e.Graphics, value, font, new Rectangle(text.Left, text.Top, Math.Max(0, nw), text.Height), color, flags);
                        var pill = new Rectangle(text.Left + nw + (int)(6 * k), text.Top + (text.Height - (int)(18 * k)) / 2, bw, (int)(18 * k));
                        Box(e.Graphics, pill, 4 * k, pc != null ? pc[0] : Dark.WarnBack, Color.Empty, 0);
                        TextRenderer.DrawText(e.Graphics, badge, small, pill, pc != null ? pc[1] : Dark.WarnText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    }
                }
                finally { if (own != null) own.Dispose(); }
            };
        }

        // Widths again after filling a list: a vertical scroll bar that came with the rows sends no Resize.
        public static void Fit(ListView list)
        {
            TableLook look;
            if (!Looks.TryGetValue(list, out look)) return;
            list.BeginUpdate();   // only redrawing makes the list drop a horizontal scroll bar the old widths needed
            look.Fill();
            list.EndUpdate();
        }

        static void Repaint(ListView list, int index)
        {
            if (index < 0 || index >= (list.VirtualMode ? list.VirtualListSize : list.Items.Count)) return;
            try { list.Invalidate(list.GetItemRect(index)); } catch (ArgumentException) { }
        }

        // Table draws the check box 8 px right of where the ListView puts its own, so HitTest's StateImage misses its right half.
        public static bool OnCheck(ListView list, ListViewItem item, int x)
        {
            if (item == null) return false;
            float k = K(list);
            int left = item.Bounds.Left + (list.SmallImageList == null ? 0 : item.IndentCount * list.SmallImageList.ImageSize.Width);
            return x >= left && x < left + (int)(28 * k);   // 8 before the box, the box's 16, 4 after
        }

        static int RowAt(ListView list, int y)
        {
            int n = list.VirtualMode ? list.VirtualListSize : list.Items.Count;
            if (n == 0 || !list.IsHandleCreated) return -1;
            int top = (int)Dark.SendMessage(list.Handle, 0x1027 /* LVM_GETTOPINDEX */, IntPtr.Zero, IntPtr.Zero);
            var r = list.GetItemRect(Math.Max(0, Math.Min(top, n - 1)));
            if (y < r.Top || r.Height <= 0) return -1;
            int i = top + (y - r.Top) / r.Height;
            return i < n ? i : -1;
        }

        // The list keeps the item tooltip up anywhere on its row: close it when the mouse leaves the cell.
        static void PopTip(ListView list)
        {
            if (!list.IsHandleCreated) return;
            IntPtr tip = Dark.SendMessage(list.Handle, 0x104E /* LVM_GETTOOLTIPS */, IntPtr.Zero, IntPtr.Zero);
            if (tip == IntPtr.Zero) return;
            // TTM_POP alone does not do: the list shows the tip again on the next mouse move. Off and on resets it to wait for a fresh hover.
            Dark.SendMessage(tip, 0x0401 /* TTM_ACTIVATE */, IntPtr.Zero, IntPtr.Zero);
            Dark.SendMessage(tip, 0x0401 /* TTM_ACTIVATE */, (IntPtr)1, IntPtr.Zero);
        }
    }

    sealed class WbMetric : Button, IOwnPaint
    {
        public int Index;
        public int Count { get; set; }
        public bool Active;
        public WbMetric()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Fill;
            Cursor = Cursors.Hand;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            float k = Wb.K(this);
            var ink = !Enabled ? Dark.Muted : Index == 0 ? Dark.Info : Index == 1 ? Dark.WarnText : Index == 2 ? Dark.Good : Dark.Bad;
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            Wb.Box(g, ClientRectangle, 9*k, Active ? Dark.RowSel : Dark.Card, Active || Focused ? ink : Dark.Border);
            var r = Rectangle.Inflate(ClientRectangle, -(int)(14*k), 0);
            if (r.Width > 170*k)
            {
                DrawMark(g, Index, r.Left, r.Top + r.Height / 2f - 10*k, 20*k, ink);
                r.X += (int)(30*k);
                r.Width -= (int)(30*k);
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            using (var number = Wb.Ui(this, 25, FontStyle.Bold))
            {
                string n = Count < 0 ? "—" : Count.ToString("N0");
                TextRenderer.DrawText(g, n, number, r, ink, flags | TextFormatFlags.Right);
                r.Width -= TextRenderer.MeasureText(g, n, number).Width;
            }
            TextRenderer.DrawText(g, Text, Font, r, Enabled ? Dark.Text : Dark.Muted, flags | TextFormatFlags.EndEllipsis);
        }

        public static void DrawMark(Graphics g, int index, float x, float y, float size, Color ink)
        {
            var state = g.Save();
            g.TranslateTransform(x,y);
            g.ScaleTransform(size / 24, size / 24);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(ink, 1.8f))
            {
                if (index == 0)
                {
                    g.DrawLine(pen, 12, 2, 12, 15);
                    g.DrawLines(pen, new[] { new Point(7,10), new Point(12,15), new Point(17,10) });
                    g.DrawLines(pen, new[] { new Point(3,16), new Point(3,21), new Point(21,21), new Point(21,16) });
                }
                else if (index == 1)
                {
                    g.DrawArc(pen, 3, 3, 18, 18, 35, 300);
                    g.DrawLines(pen, new[] { new Point(21,2), new Point(21,9), new Point(14,9) });
                }
                else
                {
                    g.DrawEllipse(pen, 2, 2, 20, 20);
                    if (index == 2) g.DrawLines(pen, new[] { new Point(7,12), new Point(11,16), new Point(17,9) });
                    else { g.DrawLine(pen, 12, 6, 12, 14); g.DrawLine(pen, 12, 16, 12, 18); }
                }
            }
            g.Restore(state);
        }

        }

    // A button as the mock draws them: rounded, its own colors per kind, hover and focus.
    // Prefix: a muted word before the text ("소스"); Arrow: a muted ▾ after it; Glyph: an icon instead of text.
    sealed class WbButton : Button, IOwnPaint
    {
        public enum Look { Normal, Accent, Ghost, Dashed, Segment, Chip, Icon }
        public Look Kind;
        public bool On;            // a picked segment
        public string Prefix;
        public bool Arrow;
        public float Px = 34;      // height in the mock's px
        public Action<Graphics, Rectangle, Color> Glyph;
        bool _hot, _down;

        public WbButton(Look kind = Look.Normal)
        {
            Kind = kind;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Cursor = Cursors.Hand;
            if (kind == Look.Segment) Px = 28;
            if (kind == Look.Chip || kind == Look.Dashed) Px = 26;
            if (kind == Look.Accent) Px = 38;
        }

        public void Set(bool on) { if (On != on) { On = on; Invalidate(); } }

        Font TextFont()
        {
            float px = Kind == Look.Accent ? 14 : Kind == Look.Segment || Kind == Look.Chip || Kind == Look.Dashed || Kind == Look.Ghost ? 12 : 13;
            return Wb.Ui(this, px, Kind == Look.Accent || (Kind == Look.Segment && On) ? FontStyle.Bold : FontStyle.Regular);
        }

        int Pad() { return (int)((Kind == Look.Accent ? 20 : Kind == Look.Chip || Kind == Look.Dashed || Kind == Look.Ghost ? 10 : 12) * Wb.K(this)); }

        public override Size GetPreferredSize(Size proposed)
        {
            var size = FullSize();
            return MaximumSize.Width > 0 && size.Width > MaximumSize.Width ? new Size(MaximumSize.Width, size.Height) : size;   // the text then ends in "..."
        }

        // The size that shows the whole text, whatever MaximumSize is.
        public Size FullSize()
        {
            float k = Wb.K(this);
            int h = (int)(Px * k);
            if (Kind == Look.Icon) return new Size(h, h);
            int w = 0;
            using (var f = TextFont())
            using (var g = CreateGraphics())
            {
                // measured bold, so a segment keeps its width when picked
                using (var b = new Font(f, FontStyle.Bold)) w += TextRenderer.MeasureText(g, Text, Kind == Look.Segment ? b : f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                if (!string.IsNullOrEmpty(Prefix)) w += TextRenderer.MeasureText(g, Prefix, f, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(8 * k);
                if (Arrow) w += TextRenderer.MeasureText(g, "▾", f, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(8 * k);
            }
            return new Size(Math.Max(w + 2 * Pad(), MinimumSize.Width), h);   // a table sizes its column from this, not from MinimumSize
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (Parent != null) Parent.PerformLayout(); Invalidate(); }

        Color Under()
        {
            var rp = Parent as RoundPanel;
            return rp != null ? rp.Fill() : Parent != null ? Parent.BackColor : Dark.Back;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Wb.K(this);
            g.Clear(Under());
            var r = ClientRectangle;
            Color fill, border = Color.Empty, fore;
            float radius = 8 * k;
            bool dashed = false;
            switch (Kind)
            {
                case Look.Accent:
                    fill = !Enabled ? Dark.Field : _hot ? (Dark.Light ? ControlPaint.Dark(Dark.Accent, .1f) : ControlPaint.Light(Dark.Accent, .2f)) : Dark.Accent;
                    fore = Enabled ? Dark.OnAccent : Dark.Disabled;
                    if (!Enabled) border = Dark.Border;
                    break;
                case Look.Ghost:
                    fill = _hot && Enabled ? Dark.NavOn : Color.Empty; fore = Enabled ? Dark.Muted : Dark.Disabled; radius = 6 * k; break;
                case Look.Dashed:
                    fill = _hot && Enabled ? Dark.NavOn : Color.Empty; border = Dark.Dash; dashed = true; fore = Enabled ? Dark.Text2 : Dark.Disabled; radius = 6 * k; break;
                case Look.Segment:
                    fill = On ? Dark.SegOn : _hot && Enabled ? Dark.NavOn : Color.Empty; fore = !Enabled ? Dark.Disabled : On ? Dark.SegOnText : Dark.Muted; radius = 6 * k; break;
                case Look.Chip:
                    fill = _hot ? ControlPaint.Light(Dark.ChipBack, Dark.Light ? -.05f : .15f) : Dark.ChipBack; fore = Dark.ChipText; radius = 6 * k; break;
                default:   // Normal, Icon
                    fill = _hot && Enabled ? Dark.NavOn : Dark.Field; border = Dark.Border; fore = Enabled ? Dark.Text : Dark.Disabled; break;
            }
            if (_down && Enabled && Kind != Look.Accent) fill = Dark.Selected;
            bool ring = Focused && ShowFocusCues;
            // The ring is the accent: on an accent fill it would vanish, so the fill steps in and the ring sits on the background.
            int gap = ring && Kind == Look.Accent ? (int)(5 * k) : 0;   // the 2 px ring, then 3 px of background
            Wb.Box(g, Rectangle.Inflate(r, -gap, -gap), Math.Max(1, radius - gap), fill, border, 1, dashed);
            if (ring) Wb.Box(g, r, radius, Color.Empty, Dark.Accent, 2 * k);
            if (Glyph != null)
            {
                int s = (int)(16 * k);
                Glyph(g, new Rectangle((r.Width - s) / 2, (r.Height - s) / 2, s, s), fore);
                return;
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            using (var f = TextFont())
            {
                var muted = Enabled ? (Kind == Look.Chip ? Dark.ChipText : Dark.Muted) : Dark.Disabled;
                int pw = string.IsNullOrEmpty(Prefix) ? 0 : TextRenderer.MeasureText(g, Prefix, f, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(8 * k);
                int aw = Arrow ? TextRenderer.MeasureText(g, "▾", f, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(8 * k) : 0;
                int tw = TextRenderer.MeasureText(g, Text, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                int x = Math.Max(Pad(), (r.Width - pw - tw - aw) / 2);
                if (pw > 0) TextRenderer.DrawText(g, Prefix, f, new Rectangle(x, 0, pw, r.Height), muted, flags);
                x += pw;
                int room = Math.Max(0, Math.Min(tw, r.Width - x - aw - Pad()));
                TextRenderer.DrawText(g, Text, f, new Rectangle(x, 0, room + 1, r.Height), fore, flags);
                if (aw > 0) TextRenderer.DrawText(g, "▾", f, new Rectangle(x + room + (int)(8 * k), 0, aw, r.Height), muted, flags);
            }
        }
    }

    // A row of controls on one rounded box (the mock's segment group): Fill inside, a Border line.
    sealed class RoundPanel : FlowLayoutPanel, IOwnPaint
    {
        public float Radius = 9;
        public RoundPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = false;
        }
        public Color Fill() { return Dark.Field; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Dark.Back);
            Wb.Box(e.Graphics, ClientRectangle, Radius * Wb.K(this), Fill(), Dark.Border);
        }
    }

    // The mock's search field: a magnifier, the text box, a "Ctrl F" key cap, on a rounded box
    // with the accent border while typing in it.
    sealed class SearchBox : Panel, IOwnPaint
    {
        readonly TextBox _box;
        public SearchBox(TextBox box)
        {
            _box = box;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            box.BorderStyle = BorderStyle.None;
            box.Margin = Padding.Empty;
            Controls.Add(box);
            box.GotFocus += delegate { Invalidate(); };
            box.LostFocus += delegate { Invalidate(); };
            Click += delegate { box.Focus(); };
            Cursor = Cursors.IBeam;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            float k = Wb.K(this);
            int left = (int)(33 * k), right = (int)(62 * k);
            _box.Width = Math.Max(10, Width - left - right);
            _box.Location = new Point(left, (Height - _box.Height) / 2);
            _box.BackColor = Dark.Field;
            _box.ForeColor = Dark.Text;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float k = Wb.K(this);
            g.Clear(Parent != null ? Parent.BackColor : Dark.Back);
            Wb.Box(g, ClientRectangle, 8 * k, Dark.Field, _box.Focused ? Dark.Accent : Dark.Border, _box.Focused ? 1.5f * k : 1);
            int s = (int)(15 * k);
            Wb.Magnifier(g, new Rectangle((int)(10 * k), (Height - s) / 2, s, s), Dark.Muted);
            using (var mono = Wb.Mono(11))
            {
                var size = TextRenderer.MeasureText(g, "Ctrl F", mono, Size.Empty, TextFormatFlags.NoPadding);
                var cap = new Rectangle(Width - (int)(10 * k) - size.Width - (int)(10 * k), (Height - size.Height - (int)(4 * k)) / 2, size.Width + (int)(10 * k), size.Height + (int)(4 * k));
                Wb.Box(g, cap, 4 * k, Color.Empty, Dark.Border);
                TextRenderer.DrawText(g, "Ctrl F", mono, cap, Dark.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (_box.BackColor != Dark.Field) { _box.BackColor = Dark.Field; _box.ForeColor = Dark.Text; }   // after a theme switch
        }
    }

    // The status dot of the bottom bar.
    sealed class Dot : Control, IOwnPaint
    {
        bool _failed;
        public bool Failed { set { _failed = value; Invalidate(); } }   // red instead of green
        public Dot() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Dark.Back);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int d = Math.Min(Width, (int)(8 * Wb.K(this)));
            using (var b = new SolidBrush(_failed ? Dark.Bad : Dark.Ok)) e.Graphics.FillEllipse(b, (Width - d) / 2f, (Height - d) / 2f, d, d);
        }
    }
    // A small window beside a long job (making packs): its progress bar, the packs being made, the time taken and left.
    // Not modal: closing it only hides it, the job goes on (and ends in its own box, with the log). It shows itself.
    sealed class ProgressWindow : Form
    {
        readonly DriverService.PackProgress _p;
        public DriverService.PackProgress Progress { get { return _p; } }
        readonly Label _step = new Label { AutoSize = true }, _count = new Label { AutoSize = true }, _running = new Label { AutoEllipsis = true, Dock = DockStyle.Fill },
                       _time = new Label { AutoSize = true };
        readonly Bar _bar = new Bar();
        readonly Timer _tick = new Timer { Interval = 1000 };

        public ProgressWindow(Form owner, DriverService.PackProgress p, string title, Action showLog)
        {
            _p = p;
            float k = owner.DeviceDpi / 96f;
            Text = title; Owner = owner; ShowInTaskbar = false; MinimizeBox = MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.Manual; Font = owner.Font;
            ClientSize = new Size((int)(420 * k), (int)(170 * k));
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding((int)(16 * k)) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _step.Font = Wb.Ui(owner, 14, FontStyle.Bold);
            _bar.Dock = DockStyle.Fill; _bar.Height = (int)(8 * k); _bar.Margin = new Padding(0, (int)(8 * k), 0, (int)(8 * k));
            var log = new WbButton(WbButton.Look.Ghost) { Text = Lang.T("로그 보기"), AutoSize = true, Anchor = AnchorStyles.Right };
            log.Click += delegate { showLog(); };
            grid.Controls.Add(_step, 0, 0); grid.Controls.Add(_count, 1, 0);
            grid.Controls.Add(_bar, 0, 1); grid.SetColumnSpan(_bar, 2);
            grid.Controls.Add(_running, 0, 2); grid.SetColumnSpan(_running, 2);
            grid.Controls.Add(_time, 0, 3); grid.Controls.Add(log, 1, 3);
            for (int r = 0; r < 4; r++) grid.RowStyles.Add(new RowStyle(r == 2 ? SizeType.Percent : SizeType.AutoSize, 100));
            Controls.Add(grid);
            Dark.Apply(this);
            _running.ForeColor = _time.ForeColor = _count.ForeColor = Dark.Muted;
            // Bottom right of the owner, where it hides the least of the list.
            Location = new Point(owner.Right - Width - (int)(24 * k), owner.Bottom - Height - (int)(24 * k));
            // Shown by the timer, a second in: a job that ends sooner (a list read from its index) doesn't flash a window.
            _tick.Tick += delegate { if (!Visible) Show(); Fill(); };
            Fill();
            _tick.Start();
        }

        void Fill()
        {
            lock (_p)
            {
                _step.Text = _p.Step.Length > 0 ? _p.Step : Lang.T("드라이버팩 만드는 중");
                // One pack: no parts to count, the bar only moves.
                bool one = _p.Packs <= 1 || _p.Total <= 0;
                _bar.Share = one ? -1 : (float)_p.DoneWeight / _p.Total;
                _count.Text = one ? "" : string.Format(Lang.T("팩 {0}/{1}"), _p.Done, _p.Packs) + " · " + (100 * _p.DoneWeight / _p.Total) + "%";
                _running.Text = _p.Running.Count > 0 ? string.Format(Lang.T("만드는 중: {0}"), string.Join(", ", _p.Running)) : "";
            }
            var left = _p.Left();
            _time.Text = string.Format(Lang.T("걸린 시간 {0}"), _p.Clock.Elapsed.ToString(@"h\:mm\:ss")) + " · "
                + (left == null ? Lang.T("남은 시간 계산 중...") : left.Value.TotalSeconds < 60 ? Lang.T("곧 끝남")
                   : string.Format(Lang.T("남은 시간 약 {0}"), left.Value.ToString(@"h\:mm\:ss")));
            _bar.Invalidate();
        }

        protected override void Dispose(bool disposing) { if (disposing) _tick.Dispose(); base.Dispose(disposing); }

        // The bar: Share 0..1, or -1 for a block sliding along (nothing to count).
        sealed class Bar : Control, IOwnPaint
        {
            public float Share;
            float _slide;
            public Bar() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(Parent.BackColor);
                var r = new Rectangle(0, 0, Width - 1, Height - 1);
                float radius = Height / 2f;
                Wb.Box(e.Graphics, r, radius, Dark.Track, Dark.Track);
                if (Share < 0)
                {
                    _slide = (_slide + .12f) % 1.3f;   // a step a second, by the window's timer
                    int w = Width / 4, x = (int)((_slide - .3f) * Width);
                    var b = Rectangle.Intersect(r, new Rectangle(x, 0, w, Height - 1));
                    if (b.Width > 1) Wb.Box(e.Graphics, b, radius, Dark.Accent, Dark.Accent);
                }
                else if (Share > 0)
                    Wb.Box(e.Graphics, new Rectangle(0, 0, Math.Max(Height, (int)(r.Width * Math.Min(1, Share))), Height - 1), radius, Dark.Accent, Dark.Accent);
            }
        }
    }
}
