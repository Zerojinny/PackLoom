using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    // My packs: the packs in a folder that carry a record (drvpack.txt), what each holds, and how it
    // stands against a source now (newer drivers, drivers gone); a rebuild opens the driver pack window
    // with the drivers to build it from ticked.
    // Layout (UI 시안 B, as the pack window): top = folder, search, 기록 만들기, theme; left = my packs as cards;
    // center = the pack's INFs with their status, filtered by it; right = the pack, its source, the source
    // to compare with, the counts, 새 버전 확인; bottom = the check's summary, the log, 다시 만들기.
    sealed class MyPacksForm : Form
    {
        static string T(string ko) { return Lang.T(ko); }

        static readonly string[] FilterNames = { T("전체"), T("새 버전"), T("같음"), T("소스에 없음") };

        // A check of one pack: kept per pack file until the folder is read again.
        sealed class Result { public List<PackUpdate> Updates; public string Source; public DateTime At; }

        readonly PackForm _packWindow;
        readonly WbButton _folderBtn = new WbButton { Prefix = T("폴더") }, _refresh = new WbButton(), _addRecord = new WbButton(WbButton.Look.Dashed),
                          _themeBtn = new WbButton(WbButton.Look.Icon), _sourceBtn = new WbButton { Arrow = true, Px = 36 }, _check = new WbButton { Px = 36 },
                          _rebuild = new WbButton(WbButton.Look.Accent), _addDrivers = new WbButton { Arrow = true }, _logBtn = new WbButton(WbButton.Look.Ghost),
                          _checkAll = new WbButton(WbButton.Look.Ghost), _rebuildAll = new WbButton();
        readonly WbButton[] _filterBtns = FilterNames.Select(n => new WbButton(WbButton.Look.Segment)).ToArray();
        readonly TextBox _search = new TextBox(), _log = new TextBox();
        readonly ListBox _packs = new ListBox();
        readonly ListView _infs = new ListView();
        readonly Label _packsCap = new Label(), _title = new Label(), _count = new Label(), _inName = new Label(), _inSub = new Label(),
                       _inSource = new Label(), _note = new Label(), _summary = new Label(), _checkedAt = new Label();
        readonly StatCard[] _stats = { new StatCard(T("새 버전"), 0), new StatCard(T("같음"), 1), new StatCard(T("소스에 없음"), 2) };
        readonly ContextMenuStrip _sourceMenu = new ContextMenuStrip(), _addMenu = new ContextMenuStrip();
        readonly ToolTip _tips = new ToolTip();
        readonly Dictionary<string, Result> _results = new Dictionary<string, Result>(StringComparer.OrdinalIgnoreCase);
        List<PackManifest> _all = new List<PackManifest>();
        string _dir = "", _src = "";
        int _filter, _hot = -1;
        bool _busy;
        PackManifest _shown;

        public MyPacksForm(PackForm packWindow)
        {
            _packWindow = packWindow;
            Text = T("PackLoom - 내 팩 관리");
            Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 9.75f);   // the mock's 13 px
            float k = DeviceDpi / 96f;
            Func<int, int> px = n => (int)(n * k);
            ClientSize = new Size(px(1280), px(800));
            MinimumSize = new Size(px(900), px(520));
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyData != (Keys.Control | Keys.F)) return;
                _search.Focus();
                _search.SelectAll();
                e.Handled = e.SuppressKeyPress = true;
            };

            // ---- top bar: title, folder, refresh, search, 기록 만들기, theme ----
            Setup(_folderBtn, "", () =>
            {
                var picked = Dark.PickFolder(this, T("내가 만든 드라이버팩이 있는 폴더"), _dir);
                if (picked != null) { _dir = picked; Reload(); }
            });
            Setup(_refresh, T("새로 고침"), Reload);
            Setup(_addRecord, T("+ 기록 만들기"), AddRecords);
            _tips.SetToolTip(_addRecord, T("기록(drvpack.txt)이 없는 팩에 팩 안의 INF로 기록을 만들어 넣습니다."));
            Setup(_themeBtn, "", () =>
            {
                Dark.Toggle();
                DriverService.LightTheme = Dark.Light;
                try { DriverService.SaveSettings(DriverService.SettingsFile); } catch (Exception ex) { Log(T("테마를 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message); }
            });
            _themeBtn.Glyph = (g, r, c) => (Dark.Light ? (Action<Graphics, Rectangle, Color>)Wb.Moon : Wb.Sun)(g, r, c);   // follows a switch from any window
            _themeBtn.AccessibleName = T("다크/라이트 모드 바꾸기");
            _tips.SetToolTip(_themeBtn, _themeBtn.AccessibleName);
            _search.AccessibleName = T("찾기");
            _search.HandleCreated += delegate { SendMessage(_search.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, T("팩, 장치, INF")); };
            _search.TextChanged += delegate { FillPacks(); };
            var search = new SearchBox(_search) { Size = new Size(px(220), px(34)) };
            var appTitle = new Label { Text = "PackLoom", AutoSize = true, Font = Wb.Ui(this, 15, FontStyle.Bold) };
            var top = Dark.Row(7);
            top.ColumnStyles[3] = new ColumnStyle(SizeType.Percent, 100);
            var topItems = new Control[] { appTitle, _folderBtn, _refresh, null, search, _addRecord, _themeBtn };
            for (int i = 0; i < topItems.Length; i++)
            {
                if (topItems[i] == null) continue;
                topItems[i].Anchor = AnchorStyles.Left;
                topItems[i].Margin = new Padding(i == 0 ? 0 : px(5), 0, i == 0 ? px(13) : px(5), 0);
                top.Controls.Add(topItems[i], i, 0);
            }
            top.Padding = new Padding(px(16), px(10), px(16), px(10));
            Wb.Edges(top, AnchorStyles.Bottom);

            // ---- left: my packs, a card each (name and size; when, INFs, new versions found) ----
            _packs.DrawMode = DrawMode.OwnerDrawFixed;
            _packs.IntegralHeight = false;
            _packs.BorderStyle = BorderStyle.None;
            _packs.Dock = DockStyle.Fill;
            _packs.ItemHeight = px(58);
            _packs.Margin = new Padding(0);
            _packs.DrawItem += DrawPack;
            _packs.MouseMove += (s, e) =>
            {
                int at = _packs.IndexFromPoint(e.Location);
                if (at == _hot) return;
                if (_hot >= 0 && _hot < _packs.Items.Count) _packs.Invalidate(_packs.GetItemRectangle(_hot));
                _hot = at;
                if (_hot >= 0) _packs.Invalidate(_packs.GetItemRectangle(_hot));
            };
            _packs.MouseLeave += delegate { if (_hot >= 0 && _hot < _packs.Items.Count) _packs.Invalidate(_packs.GetItemRectangle(_hot)); _hot = -1; };
            _packs.SelectedIndexChanged += delegate { ShowPack(); };
            _packsCap.AutoSize = true;
            _packsCap.ForeColor = Dark.Muted;
            _packsCap.Font = Wb.Ui(this, 11, FontStyle.Bold);
            _packsCap.Margin = new Padding(px(8), 0, 0, px(8));
            _packsCap.Anchor = AnchorStyles.Left;
            Setup(_checkAll, T("모두 확인"), CheckAll);
            _checkAll.Anchor = AnchorStyles.Right;
            _checkAll.Margin = new Padding(0, 0, 0, px(8));
            _tips.SetToolTip(_checkAll, T("목록의 모든 팩을 비교할 소스와 비교해 새 버전을 찾습니다."));
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0), Padding = new Padding(px(10), px(14), px(10), px(12)) };
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            left.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(_packsCap, 0, 0);
            left.Controls.Add(_checkAll, 1, 0);
            left.Controls.Add(_packs, 0, 1);
            left.SetColumnSpan(_packs, 2);
            Wb.Edges(left, AnchorStyles.Right);

            // ---- center: the pack's name, the status filter, counts; its INFs ----
            var seg = new RoundPanel { Padding = new Padding(px(3)) };
            for (int f = 0; f < FilterNames.Length; f++)
            {
                int at = f;
                Setup(_filterBtns[f], FilterNames[f], () => { _filter = at; ShowPack(); });
                _filterBtns[f].Margin = new Padding(0, 0, f < FilterNames.Length - 1 ? px(2) : 0, 0);
                _filterBtns[f].AccessibleName = T("보기: ") + FilterNames[f];
                seg.Controls.Add(_filterBtns[f]);
            }
            // The pack name gives way (…) when the bar is short: the filters and the count keep their width (English is longer).
            _title.AutoEllipsis = true;
            _title.TextAlign = ContentAlignment.MiddleLeft;
            _title.Font = Wb.Ui(this, 14, FontStyle.Bold);
            _count.AutoSize = true;
            _count.ForeColor = Dark.Muted;
            _count.Font = Wb.Ui(this, 12);
            var bar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = new Padding(0), Padding = new Padding(px(14), px(10), px(14), px(10)) };
            for (int i = 0; i < 4; i++) bar.ColumnStyles.Add(new ColumnStyle(i == 0 ? SizeType.Percent : SizeType.AutoSize, 100));
            var barItems = new Control[] { _title, seg, null, _count };
            for (int i = 0; i < barItems.Length; i++)
            {
                if (barItems[i] == null) continue;
                if (i == 0) barItems[i].Dock = DockStyle.Fill; else barItems[i].Anchor = i == 3 ? AnchorStyles.Right : AnchorStyles.Left;
                barItems[i].Margin = new Padding(0, 0, i == 0 ? px(10) : px(4), 0);
                bar.Controls.Add(barItems[i], i, 0);
            }
            Wb.Edges(bar, AnchorStyles.Bottom);
            _infs.Dock = DockStyle.Fill;
            _infs.View = View.Details;
            _infs.FullRowSelect = true;
            _infs.MultiSelect = false;
            _infs.ShowItemToolTips = true;
            foreach (var c in new[] { T("장치"), T("상태"), T("지금 버전"), T("새 버전"), "INF" }) _infs.Columns.Add(c);
            Wb.Table(_infs, new[] { 2, 3, 4 }, new[] { 2 }, new[] { .32f, .20f, .16f, .16f, .16f }, Pill);
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            center.Controls.Add(bar, 0, 0);
            center.Controls.Add(_infs, 0, 1);

            // ---- right: the pack, its source, the source to compare with, the counts, 새 버전 확인 ----
            Dark.AddMenu(_sourceMenu, T("폴더..."), () =>
            {
                var picked = Dark.PickFolder(this, T("비교할 드라이버 소스 (새 SDIO drivers 폴더 등)"), DriverService.BrowseStart(_src));
                if (picked != null) SetSource(picked);
            });
            Dark.AddMenu(_sourceMenu, T("팩 파일..."), () =>
            {
                using (var f = new OpenFileDialog { Title = T("비교할 드라이버 팩"), Filter = T("드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim"), InitialDirectory = DriverService.BrowseStart(_src) })
                    if (f.ShowDialog(this) == DialogResult.OK) SetSource(f.FileName);
            });
            Dark.AddMenu(_sourceMenu, T("만든 소스로"), () => { var m = Selected(); if (m != null) SetSource(m.Source); });
            Dark.MenuButton(_sourceBtn, _sourceMenu);
            _sourceBtn.AccessibleName = T("비교할 소스");
            Setup(_check, T("새 버전 확인"), Check);
            int wide = px(300);
            var kind = Caption(T("선택한 팩"), px);
            kind.Font = Wb.Ui(this, 11, FontStyle.Bold);
            kind.Margin = new Padding(0);
            _inName.Font = Wb.Ui(this, 16, FontStyle.Bold);
            _inName.Margin = new Padding(0, px(6), 0, px(4));
            _inSub.Font = Wb.Ui(this, 12);
            _inSub.ForeColor = Dark.Muted;
            _inSource.Font = Wb.Mono(12);
            _inSource.ForeColor = Dark.Text3;
            _note.Font = Wb.Ui(this, 12);
            _note.ForeColor = Dark.Text3;
            _note.Text = T("새 버전은 같은 하드웨어 ID를 같은 Windows에서 지원하는 드라이버만 고릅니다. 소스에 없는 INF는 다시 만들면 빠집니다.");
            _note.Margin = new Padding(0, px(14), 0, 0);
            foreach (var l in new[] { _inName, _inSub, _inSource, _note }) { l.AutoSize = true; l.MaximumSize = new Size(wide, 0); }
            _sourceBtn.Anchor = _check.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _sourceBtn.AutoSize = _check.AutoSize = false;   // the column's width, however long the path
            _sourceBtn.Height = _check.Height = px(36);
            _sourceBtn.Margin = new Padding(0);
            _check.Margin = new Padding(0, px(14), 0, 0);
            var stats = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, px(16), 0, 0) };
            for (int i = 0; i < 3; i++)
            {
                stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
                _stats[i].Height = px(64);
                _stats[i].Dock = DockStyle.Fill;
                _stats[i].Margin = new Padding(i == 0 ? 0 : px(4), 0, i == 2 ? 0 : px(4), 0);
                stats.Controls.Add(_stats[i], i, 0);
            }
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(px(16)), Margin = new Padding(0) };
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var c in new Control[] { kind, _inName, _inSub, Caption(T("만든 소스"), px), _inSource, Caption(T("비교할 소스"), px), _sourceBtn, stats, _note, _check })
            {
                right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                right.Controls.Add(c, 0, right.RowStyles.Count - 1);
            }
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Wb.Edges(right, AnchorStyles.Left);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290 * k));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340 * k));
            body.Controls.Add(left, 0, 0);
            body.Controls.Add(center, 1, 0);
            body.Controls.Add(right, 2, 0);

            // ---- the log (a 0 px row until 로그 opens it: never hidden, it would lose its window) ----
            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.None;   // closed: a 0 px box would still draw its scroll bars' corner
            _log.WordWrap = false;
            _log.Font = new Font("Consolas", 9f);
            _log.Margin = new Padding(0);
            Setup(_logBtn, T("로그 ▸"), () => OpenLog(null));

            // ---- bottom bar: status dot, the check's summary and time, the log; 다시 만들기 ----
            Setup(_rebuild, T("다시 만들기"), Rebuild);
            _addDrivers.Text = T("드라이버 추가");
            Dark.AddMenu(_addMenu, T("드라이버팩 창에서 고르기"), () => AddDrivers());
            _addMenu.Items.Add(new ToolStripSeparator());
            Dark.AddMenu(_addMenu, T("PC 목록 파일 더하기..."), () => AddDrivers(pcs: true));
            Dark.AddMenu(_addMenu, T("INF 목록 파일 더하기..."), () => AddDrivers(infs: true));
            Dark.MenuButton(_addDrivers, _addMenu);
            _tips.SetToolTip(_addDrivers, T("팩의 드라이버를 버전 그대로 체크해 드라이버팩 창을 엽니다. PC 목록이나 INF를 더한 뒤 팩을 다시 만듭니다."));
            Setup(_rebuildAll, T("새 버전 모두 다시 만들기"), RebuildAll);
            _tips.SetToolTip(_rebuildAll, T("확인한 팩 중 새 버전이 있는 팩을 모두 다시 만듭니다. 나눠 만든 팩은 한 벌 통째로 만듭니다."));
            _rebuild.MinimumSize = new Size(px(120), 0);
            _summary.AutoSize = true;
            _summary.Font = Wb.Ui(this, 13);
            _checkedAt.AutoSize = true;
            _checkedAt.ForeColor = Dark.Muted;
            _checkedAt.Font = Wb.Ui(this, 12);
            var dot = _dot = new Dot { Size = new Size(px(8), px(16)) };
            var bottom = Dark.Row(8);
            bottom.ColumnStyles[4] = new ColumnStyle(SizeType.Percent, 100);
            var bottomItems = new Control[] { dot, _summary, _checkedAt, _logBtn, null, _addDrivers, _rebuildAll, _rebuild };
            for (int i = 0; i < bottomItems.Length; i++)
            {
                if (bottomItems[i] == null) continue;
                bottomItems[i].Anchor = AnchorStyles.Left;
                bottomItems[i].Margin = new Padding(i == 0 ? 0 : px(6), 0, px(6), 0);
                bottom.Controls.Add(bottomItems[i], i, 0);
            }
            bottom.Padding = new Padding(px(16), px(10), px(16), px(10));
            Wb.Edges(bottom, AnchorStyles.Top);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new Padding(0) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));   // the log: 150 px when open
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(top, 0, 0);
            root.Controls.Add(body, 0, 1);
            root.Controls.Add(_log, 0, 2);
            root.Controls.Add(bottom, 0, 3);
            Controls.Add(root);
            Dark.Apply(this);
            Dark.Apply(_sourceMenu);
            Dark.Apply(_addMenu);
            // The mock's surfaces: bars and the right panel on Panel, the pack cards and the table on the page color.
            top.BackColor = bottom.BackColor = right.BackColor = Dark.Panel;
            _packs.BackColor = _infs.BackColor = Dark.Back;

            _dir = DriverService.MyPackFolder ?? "";
            _folderBtn.Text = _dir.Length > 0 ? _dir : T("고르기...");
            Shown += delegate { if (Directory.Exists(_dir)) Reload(); };
            FillPacks();
        }

        static void Setup(Button b, string text, Action onClick)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Click += delegate { onClick(); };
        }

        Label Caption(string text, Func<int, int> px)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Dark.Muted, Font = Wb.Ui(this, 12), Margin = new Padding(0, px(14), 0, px(6)) };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, string l);

        Dot _dot;
        void Log(string text) { _log.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, text)); }

        // Opens or closes the log row (open: true/false; null: the other way).
        // A progress window for reading a source, which can take minutes the first time.
        ProgressWindow Reading() { return new ProgressWindow(this, new DriverService.PackProgress { Step = T("소스를 읽는 중") }, Text, () => OpenLog(true)); }

        // Runs off the UI thread; the packs it couldn't read go to the log.
        List<InfRecord> ReadSource(string src, DriverService.PackProgress progress)
        {
            var errors = new List<string>();
            var records = DriverService.ListRecords(src, errors, progress);
            if (errors.Count > 0) BeginInvoke((Action)(() => { foreach (var e in errors) Log(T("소스를 읽지 못함: ") + e); }));
            return records;
        }

        void OpenLog(bool? open)
        {
            var rows = ((TableLayoutPanel)_log.Parent).RowStyles;
            bool now = open ?? rows[2].Height == 0;
            rows[2] = new RowStyle(SizeType.Absolute, now ? 150 * DeviceDpi / 96f : 0);
            _log.ScrollBars = now ? ScrollBars.Both : ScrollBars.None;
            _logBtn.Text = now ? T("로그 ▾") : T("로그 ▸");
            if (now) { _log.SelectionStart = _log.TextLength; _log.ScrollToCaret(); }
        }

        PackManifest Selected() { return _packs.SelectedItem as PackManifest; }

        Result ResultOf(PackManifest m)
        {
            Result r;
            return m != null && _results.TryGetValue(m.File, out r) ? r : null;
        }

        void SetSource(string src)
        {
            _src = src ?? "";
            _sourceBtn.Text = _src.Length > 0 ? _src : T("(소스 없음)");
            _tips.SetToolTip(_sourceBtn, _src);
        }

        // The list stays enabled (a disabled list turns light in the dark theme); the buttons wait.
        void SetBusy(bool busy, string what)
        {
            _busy = busy;
            foreach (var c in new Control[] { _folderBtn, _refresh, _addRecord, _sourceBtn, _check, _rebuild, _addDrivers, _checkAll, _rebuildAll }) c.Enabled = !busy;
            UseWaitCursor = busy;
            _dot.Failed = false;
            if (busy) _summary.Text = what;
            else ShowPack();
        }

        async void Reload()
        {
            string dir = (_dir ?? "").Trim().Trim('"');
            _folderBtn.Text = dir.Length > 0 ? dir : T("고르기...");
            if (!Directory.Exists(dir)) { Log(T("폴더가 없습니다: ") + dir); OpenLog(true); return; }
            DriverService.RememberMyPackFolder(dir);
            SetBusy(true, T("팩의 기록을 읽는 중..."));
            var errors = new List<string>();
            List<PackManifest> packs;
            try { packs = await Task.Run(() => DriverService.ListMyPacks(dir, errors)); }
            catch (Exception ex) { Log(T("팩을 읽지 못했습니다: ") + ex.Message); packs = new List<PackManifest>(); }
            foreach (var e in errors) Log(T("읽지 못함: ") + e);
            _all = packs;
            _results.Clear();
            _shown = null;
            Log(string.Format(T("{0}: 내 팩 {1}개"), dir, packs.Count));
            _busy = false;
            FillPacks();
            SetBusy(false, "");
        }

        static bool Has(string text, string q) { return (text ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }

        // A pack shows when its name, or one of its INFs (device, path), has the search text.
        static bool Matches(PackManifest m, string q)
        {
            return q.Length == 0 || Has(Path.GetFileName(m.File), q) || m.Infs.Any(e => Has(e.Device, q) || Has(e.PackPath, q));
        }

        void FillPacks()
        {
            string q = _search.Text.Trim();
            var keep = Selected();
            var shown = _all.Where(m => Matches(m, q)).ToList();
            _packs.BeginUpdate();
            _packs.Items.Clear();
            foreach (var m in shown) _packs.Items.Add(m);
            _packs.EndUpdate();
            _packsCap.Text = string.Format(q.Length > 0 ? T("기록이 있는 팩 · {1}개 중 {0}개") : T("기록이 있는 팩 · {0}개"), shown.Count, _all.Count);
            int at = keep != null ? shown.IndexOf(keep) : -1;
            if (shown.Count > 0) _packs.SelectedIndex = at >= 0 ? at : 0;
            ShowPack();   // also when the selection stayed: the search filters the INFs too
        }

        static string SizeText(long bytes)
        {
            return bytes >= 1L << 30 ? string.Format("{0:0.0} GB", bytes / (double)(1L << 30)) : string.Format("{0:0.0} MB", bytes / (double)(1L << 20));
        }

        static long SizeOf(string file) { try { return new FileInfo(file).Length; } catch (Exception) { return 0; } }

        void DrawPack(object sender, DrawItemEventArgs e)
        {
            var g = e.Graphics;
            using (var back = new SolidBrush(_packs.BackColor)) g.FillRectangle(back, e.Bounds);
            if (e.Index < 0 || e.Index >= _packs.Items.Count) return;
            var m = (PackManifest)_packs.Items[e.Index];
            float k = Wb.K(_packs);
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var box = new Rectangle(e.Bounds.Left, e.Bounds.Top + (int)(2 * k), e.Bounds.Width, e.Bounds.Height - (int)(4 * k));
            if (sel || e.Index == _hot) Wb.Box(g, box, 7 * k, Dark.NavOn, Color.Empty);
            if (sel && _packs.Focused && (e.State & DrawItemState.NoFocusRect) == 0) Wb.Box(g, box, 7 * k, Color.Empty, Dark.Accent, 1.5f * k);
            if (sel) using (var mark = new SolidBrush(Dark.Accent)) g.FillRectangle(mark, box.Left, box.Top + (int)(8 * k), Math.Max(2, (int)(2 * k)), box.Height - (int)(16 * k));
            int pad = (int)(10 * k);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            var line1 = new Rectangle(box.Left + pad, box.Top + (int)(8 * k), box.Width - 2 * pad, (int)(20 * k));
            var line2 = new Rectangle(line1.Left, line1.Bottom + (int)(3 * k), line1.Width, (int)(18 * k));
            using (var mono = Wb.Mono(11))
            using (var name = Wb.Ui(_packs, 13, FontStyle.Bold))
            using (var small = Wb.Ui(_packs, 12))
            {
                string size = SizeText(SizeOf(m.File));
                int sw = TextRenderer.MeasureText(g, size, mono, Size.Empty, TextFormatFlags.NoPadding).Width;
                TextRenderer.DrawText(g, size, mono, line1, Dark.Muted, flags | TextFormatFlags.Right);
                TextRenderer.DrawText(g, Path.GetFileName(m.File), name, new Rectangle(line1.Left, line1.Top, line1.Width - sw - pad, line1.Height), Dark.Text, flags);
                string info = (m.Created == DateTime.MinValue ? T("만든 날 모름") : m.Created.ToString("MM-dd HH:mm")) + " · INF " + m.Infs.Count + (m.PcLists > 0 ? T(" · PC 목록") : "");
                var r = ResultOf(m);
                int newer = r == null ? 0 : r.Updates.Count(u => u.Newer);
                int bw = 0;
                if (newer > 0)
                {
                    string badge = string.Format(T("새 버전 {0}"), newer);
                    bw = TextRenderer.MeasureText(g, badge, small, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(12 * k);
                    var pill = new Rectangle(line2.Right - bw, line2.Top, bw, line2.Height);
                    Wb.Box(g, pill, 4 * k, Dark.ChipBack, Color.Empty, 0);
                    TextRenderer.DrawText(g, badge, small, pill, Dark.ChipText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                }
                TextRenderer.DrawText(g, info, small, new Rectangle(line2.Left, line2.Top, line2.Width - bw - (bw > 0 ? pad : 0), line2.Height), Dark.Muted, flags);
            }
        }

        // The status column as a pill: new in the chip colors, gone in the warning ones, the rest muted; the
        // "PC 목록" badge of the device column muted too.
        static Color[] Pill(ListViewItem item, int column)
        {
            if (column == 0) return item.Text.IndexOf(Wb.BadgeSep) >= 0 ? new[] { Dark.NavOn, Dark.Text2 } : null;
            var u = item.Tag as PackUpdate;
            if (column != 1 || u == null) return null;
            if (u.Newer) return new[] { Dark.ChipBack, Dark.ChipText };
            if (u.Missing) return new[] { Dark.WarnBack, Dark.WarnText };
            return new[] { Dark.NavOn, Dark.Text2 };
        }

        // The status pill's short word; the whole status (split into several INFs, how many IDs are gone) is in the tooltip.
        static string StatusLabel(PackUpdate u)
        {
            return u.Newer ? T("새 버전") : u.Missing ? (u.Paths.Count > 0 ? T("일부 없음") : T("소스에 없음")) : u.Moved ? T("같음 · 경로 바뀜") : T("같음");
        }

        // The selected pack's INFs (with a check of it, their status, filtered); the right panel; the bottom bar.
        void ShowPack()
        {
            var m = Selected();
            var r = ResultOf(m);
            if (m != _shown)
            {
                _shown = m;
                SetSource(m == null ? "" : r != null ? r.Source : m.Source);
            }
            for (int f = 0; f < _filterBtns.Length; f++) { _filterBtns[f].Set(f == _filter); _filterBtns[f].Enabled = r != null || f == 0; }
            int filter = r == null ? 0 : _filter;
            string q = _search.Text.Trim();
            bool byName = m != null && (q.Length == 0 || Has(Path.GetFileName(m.File), q));
            bool mixed = m != null && m.PcLists > 0 && m.Infs.Any(e => !e.FromPcs);   // all from the PC lists: said on the right
            int shown = 0;
            _infs.BeginUpdate();
            _infs.Items.Clear();
            if (m != null)
                for (int i = 0; i < m.Infs.Count; i++)
                {
                    var e = m.Infs[i];
                    var u = r != null && i < r.Updates.Count ? r.Updates[i] : null;   // CheckPack keeps the record's order
                    if (!byName && !(Has(e.Device, q) || Has(e.PackPath, q))) continue;
                    if (u != null && (filter == 1 && !u.Newer || filter == 2 && (u.Newer || u.Missing) || filter == 3 && !u.Missing)) continue;
                    string file = e.PackPath.Substring(e.PackPath.LastIndexOf('/') + 1);
                    var item = new ListViewItem(new[]
                    {
                        (e.Device.Length > 0 ? e.Device : file) + (e.FromPcs && mixed ? Wb.BadgeSep + T("PC 목록") : ""),
                        u == null ? "" : StatusLabel(u), e.DriverVer.Split(',').Last(), u == null || u.NewVer.Length == 0 ? "—" : u.NewVer.Split(',').Last(), file
                    }) { Tag = (object)u ?? e };
                    item.ToolTipText = (u == null ? "" : u.Status + "\n") + e.PackPath + (e.Class.Length > 0 ? "  (" + e.Class + ")" : "")
                                     + (u == null ? "" : u.Paths.Count == 0 ? T("\n소스에 이 드라이버가 없습니다") : T("\n다시 만들 때 쓸 소스 INF:\n") + string.Join("\n", u.Paths));
                    _infs.Items.Add(item);
                    shown++;
                }
            _infs.EndUpdate();
            Wb.Fit(_infs);
            _title.Text = m == null ? (_all.Count == 0 ? T("폴더를 고르세요") : T("팩을 고르세요")) : Path.GetFileName(m.File);
            _tips.SetToolTip(_title, _title.Text);   // the whole name when it is cut short
            _count.Text = m == null ? "" : shown == m.Infs.Count ? string.Format(T("INF {0}개"), shown) : string.Format(T("INF {0}개 중 {1}개 표시"), m.Infs.Count, shown);
            _inName.Text = m == null ? "" : Path.GetFileName(m.File);
            _inSub.Text = m == null ? "" : string.Format(T("{0} · INF {1}개 · {2}{3}"), m.Created == DateTime.MinValue ? T("만든 날 모름") : m.Created.ToString("yyyy-MM-dd HH:mm"), m.Infs.Count, SizeText(SizeOf(m.File)),
                                                         m.PcLists > 0 ? string.Format(T("\nPC 목록 {0}개 · {1}로 고름 (INF {2}개)"), m.PcLists, PackForm.ModeNames[(int)m.PickMode], m.Infs.Count(e => e.FromPcs)) : "")
                                                         + (m.Split > 0 ? string.Format(T("\n'{0}' 한 벌 {1}개 중 하나 ({2}로 나눔)"), m.Set, DriverService.SetOf(m, _all).Count, m.Split == 1 ? T("장치 종류별") : T("원본 팩별")) : "");
            _inSource.Text = m == null ? "" : m.Source.Length > 0 ? m.Source : T("(모름: 나중에 만든 기록)");
            int nNew = r == null ? 0 : r.Updates.Count(u => u.Newer), nSame = r == null ? 0 : r.Updates.Count(u => !u.Newer && !u.Missing), nGone = r == null ? 0 : r.Updates.Count(u => u.Missing);
            _stats[0].Value = r == null ? "–" : nNew.ToString();
            _stats[1].Value = r == null ? "–" : nSame.ToString();
            _stats[2].Value = r == null ? "–" : nGone.ToString();
            foreach (var s in _stats) s.Invalidate();
            if (_busy) return;
            _dot.Failed = false;
            _check.Enabled = _rebuild.Enabled = _addDrivers.Enabled = _sourceBtn.Enabled = m != null;
            _checkAll.Enabled = _all.Count > 0;
            _rebuildAll.Enabled = _all.Any(p => { var pr = ResultOf(p); return pr != null && pr.Updates.Any(u => u.Newer); });
            _summary.Text = m == null ? "" : r == null ? T("'새 버전 확인'을 누르면 비교할 소스에서 더 새 드라이버를 찾습니다.")
                          : string.Format(T("{0} 기준 · 새 버전 {1} · 같음 {2} · 없음 {3}"), r.Source, nNew, nSame, nGone);
            _checkedAt.Text = r == null ? "" : string.Format(T("{0:HH:mm} 확인"), r.At);
            _packs.Invalidate();   // the cards' new-version badges
        }

        async void Check()
        {
            var m = Selected();
            string src = _src.Trim().Trim('"');
            if (m == null) return;
            if (!DriverService.SourceExists(src)) { Log(T("비교할 소스가 없습니다: ") + src); OpenLog(true); return; }
            SetBusy(true, T("소스와 비교하는 중... (소스를 처음 읽으면 오래 걸릴 수 있습니다)"));
            Log(string.Format("{0} ↔ {1}", Path.GetFileName(m.File), src));
            using (var progress = Reading())
                try
                {
                    var records = await Task.Run(() => ReadSource(src, progress.Progress));
                    var updates = await Task.Run(() => DriverService.CheckPack(m, src, line => BeginInvoke((Action)(() => Log("  " + line))), records));
                    _results[m.File] = new Result { Updates = updates, Source = src, At = DateTime.Now };
                }
                catch (Exception ex) { Log(T("비교하지 못했습니다: ") + ex.Message); OpenLog(true); }
            SetBusy(false, "");
        }

        // Every pack of the folder against the source to compare with, read once; the cards get their new-version badges.
        async void CheckAll()
        {
            string src = _src.Trim().Trim('"');
            var packs = _all.ToList();
            if (packs.Count == 0) return;
            if (!DriverService.SourceExists(src)) { Log(T("비교할 소스가 없습니다: ") + src); OpenLog(true); _dot.Failed = true; return; }
            SetBusy(true, T("소스를 읽는 중... (처음 읽으면 오래 걸릴 수 있습니다)"));
            Log(string.Format(T("모든 팩 {0}개 ↔ {1}"), packs.Count, src));
            Action<string> log = line => BeginInvoke((Action)(() => Log("  " + line)));
            int newer = 0, failed = 0;
            using (var reading = Reading())
            try
            {
                var progress = reading.Progress;
                var records = await Task.Run(() => ReadSource(src, progress));
                progress.Start(packs.Count, packs.Count);
                lock (progress) progress.Step = T("소스와 비교하는 중");
                for (int i = 0; i < packs.Count; i++)
                {
                    var m = packs[i];
                    string name = Path.GetFileName(m.File);
                    _summary.Text = string.Format(T("소스와 비교하는 중 ({0}/{1}): {2}"), i + 1, packs.Count, name);
                    progress.Begin(name);
                    Log(name);
                    try
                    {
                        var updates = await Task.Run(() => DriverService.CheckPack(m, src, log, records));
                        _results[m.File] = new Result { Updates = updates, Source = src, At = DateTime.Now };
                        if (updates.Any(u => u.Newer)) newer++;
                        _packs.Invalidate();
                    }
                    catch (Exception ex) { failed++; Log(name + T(": 비교하지 못했습니다: ") + ex.Message); }
                    progress.End(name, 1, true);
                }
            }
            catch (Exception ex) { failed = packs.Count; Log(T("비교하지 못했습니다: ") + ex.Message); }
            _shown = null;   // the selected pack's source button shows the source just used
            SetBusy(false, "");
            _summary.Text = string.Format(T("모든 팩 {0}개 확인 · 새 버전이 있는 팩 {1}개"), packs.Count - failed, newer)
                          + (failed > 0 ? string.Format(T(" · 비교하지 못함 {0}개 (로그 참고)"), failed) : "");
            _dot.Failed = failed > 0;
            if (failed > 0) OpenLog(true);
        }

        // Every checked pack with a newer version (a split pack: its whole set), as 다시 만들기 picks them but without the pack
        // window: the checked updates for INFs ticked by hand, the pack's PC lists picked again in the new source, at the
        // pack window's compression level for the format. One question first, one box at the end.
        async void RebuildAll()
        {
            var targets = new List<List<PackManifest>>();   // each the packs made together: one, or a split set
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in _all)
            {
                var r = ResultOf(m);
                if (r == null || !r.Updates.Any(u => u.Newer) || seen.Contains(m.File)) continue;
                var set = DriverService.SetOf(m, _all);
                foreach (var p in set) seen.Add(p.File);
                // The set's other packs ticked by hand need a check against the same source (모두 확인 makes them).
                var unchecked_ = set.Where(p => p.Infs.Any(e => p.PcLists == 0 || !e.FromPcs) && (ResultOf(p) == null || !string.Equals(ResultOf(p).Source, r.Source, StringComparison.OrdinalIgnoreCase))).ToList();
                if (unchecked_.Count > 0) { Log(string.Format(T("건너뜀: {0}: 한 벌의 다른 팩을 같은 소스로 확인하지 않았습니다('모두 확인')."), m.Set)); continue; }
                targets.Add(set);
            }
            if (targets.Count == 0) { _summary.Text = T("다시 만들 팩이 없습니다. 먼저 '모두 확인'으로 새 버전을 찾으세요."); _dot.Failed = true; return; }
            Func<List<PackManifest>, string> label = set => set[0].Split > 0 ? string.Format(T("{0} (한 벌 {1}개)"), set[0].Set, set.Count) : Path.GetFileName(set[0].File);
            Func<PackManifest, IEnumerable<PackUpdate>> manualOf = p => ResultOf(p) == null ? Enumerable.Empty<PackUpdate>() : ResultOf(p).Updates.Where(u => p.PcLists == 0 || !u.Entry.FromPcs);
            int missing = targets.SelectMany(s => s).SelectMany(manualOf).Count(u => u.Paths.Count == 0);
            Func<PackManifest, bool> newer = p => ResultOf(p) != null && ResultOf(p).Updates.Any(u => u.Newer);
            // A split set counts as all its packs: one with a newer version rebuilds the whole set.
            Func<List<PackManifest>, string> boxLine = set => set[0].Split > 0 ? string.Format(T("{0}: 한 벌 {1}개 중 새 버전이 있는 팩 {2}개"), set[0].Set, set.Count, set.Count(newer))
                                                                              : Path.GetFileName(set[0].File);
            // Asked for: it writes over the packs (an irreversible overwrite), for a long while.
            // Not "n packs will be made": a split set is picked again whole and only its changed packs are written (SameAsMade),
            // which can't be counted before picking (a pack whose SDIO pack has a new version is written too).
            if (Dark.Message(this, string.Format(T("새 버전이 있는 팩 {0}개를 다시 만듭니다."), targets.Sum(s => s.Count(newer)))
                                   + (targets.Any(s => s[0].Split > 0) ? T("\n나눠 만든 팩은 한 벌을 함께 다시 고르고, 내용이 바뀐 팩만 새로 만듭니다(원본 SDIO 팩의 버전이 바뀐 팩 포함). 나머지는 건너뜁니다.") : "")
                                   + "\n\n" + string.Join("\n", targets.Take(15).Select(boxLine)) + (targets.Count > 15 ? "\n..." : "")
                                   + (missing > 0 ? string.Format(T("\n\nINF {0}개는 소스에 없어서 다시 만든 팩에서 빠집니다."), missing) : ""),
                             Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            SetBusy(true, T("다시 만드는 중..."));
            var took = System.Diagnostics.Stopwatch.StartNew();
            var progress = new DriverService.PackProgress();
            var window = new ProgressWindow(this, progress, Text, () => OpenLog(true));
            Action<string> log = line => BeginInvoke((Action)(() => Log(line)));
            var sources = new Dictionary<string, List<InfRecord>>(StringComparer.OrdinalIgnoreCase);
            var stale = new List<string>();
            int made = 0, skipped = 0, failed = 0;
            for (int t = 0; t < targets.Count; t++)
            {
                var set = targets[t];
                var m = set.First(p => ResultOf(p) != null && ResultOf(p).Updates.Any(u => u.Newer));
                string src = ResultOf(m).Source, ext = Path.GetExtension(m.File).ToLowerInvariant();
                _summary.Text = string.Format(T("다시 만드는 중 ({0}/{1}): {2}"), t + 1, targets.Count, label(set));
                progress.Start(0, 0);   // the bar slides while this set's INFs are picked
                lock (progress) progress.Step = _summary.Text;
                Log(T("다시 만들기: ") + label(set));
                try
                {
                    List<InfRecord> records;
                    if (!sources.TryGetValue(src, out records))
                    {
                        var errors = new List<string>();
                        records = await Task.Run(() => DriverService.ListRecords(src, errors));
                        foreach (var e in errors) Log(T("소스를 읽지 못함: ") + e);
                        // Part of the source unread: a pack made from the rest would lose its INFs there. null: every set on it fails.
                        sources[src] = records = errors.Count > 0 ? null : records;
                    }
                    if (records == null) { failed++; Log(T("  소스를 다 읽지 못해 다시 만들지 않습니다. 기존 팩은 그대로 둡니다.")); continue; }
                    var paths = new HashSet<string>(set.SelectMany(manualOf).SelectMany(u => u.Paths), StringComparer.OrdinalIgnoreCase);
                    PackPcs pcs = null;
                    var withPcs = set.FirstOrDefault(p => p.PcLists > 0);
                    if (withPcs != null)
                    {
                        var all = records;
                        var devices = await Task.Run(() => DriverService.LoadDeviceLists(DriverService.ExtractPcLists(withPcs.File), log));
                        var picked = await Task.Run(() => DriverService.PickForPcs(all, devices, withPcs.PickMode, log));
                        pcs = new PackPcs { Pcs = devices, Mode = withPcs.PickMode, Paths = new HashSet<string>(picked.Select(i => all[i].Path), StringComparer.OrdinalIgnoreCase) };
                        paths.UnionWith(pcs.Paths);
                    }
                    var info = new Dictionary<string, InfSummary>(StringComparer.OrdinalIgnoreCase);
                    foreach (var rec in records) if (paths.Contains(rec.Path) && !info.ContainsKey(rec.Path)) info[rec.Path] = DriverService.Summarize(rec);
                    var list = paths.Where(info.ContainsKey).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
                    if (list.Count == 0) { failed++; Log(T("  소스에 고를 INF가 없습니다.")); continue; }
                    string dir = Path.GetDirectoryName(m.File);
                    var jobs = m.Split == 0 ? new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { { m.File, list } }
                        : list.GroupBy(p => m.Split == 1 ? info[p].Class : DriverService.SourcePackOf(p, src), StringComparer.OrdinalIgnoreCase)
                              .ToDictionary(g => Path.Combine(dir, m.Set + "_" + DriverService.SafeName(g.Key) + ext), g => g.ToList(), StringComparer.OrdinalIgnoreCase);
                    var counts = await DriverService.BuildPacks(src, jobs, info, pcs, m.Split, m.Split == 0 ? null : m.Set, _packWindow.LevelFor(ext), log, progress);
                    failed += counts[0];
                    skipped += counts[1];
                    made += jobs.Count - counts[0] - counts[1];
                    if (m.Split > 0 && counts[0] == 0) stale.AddRange(set.Select(p => p.File).Where(f => !jobs.ContainsKey(f) && File.Exists(f)));
                }
                catch (Exception ex) { failed++; Log(label(set) + T(": 다시 만들지 못했습니다: ") + ex.Message); }
            }
            window.Dispose();
            SetBusy(false, "");
            string result = string.Format(T("새 버전 모두 다시 만들기: 팩 {0}개 만듦"), made)
                + (skipped > 0 ? string.Format(T(", 바뀌지 않아 건너뜀 {0}개"), skipped) : "") + (failed > 0 ? string.Format(T(", 실패 {0}개"), failed) : "");
            Log(result);
            // As 팩 만들기: long enough to walk away, so its end gets a box (with the log a click away).
            if (Dark.Message(this, result + "\n" + string.Format(T("걸린 시간 {0}"), took.Elapsed.ToString(@"h\:mm\:ss")), Text, MessageBoxButtons.YesNo,
                             failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information, MessageBoxDefaultButton.Button2, T("로그 보기"), T("닫기")) == DialogResult.Yes)
                OpenLog(true);
            PackForm.DeleteStale(this, stale, Log);
            Reload();   // the packs changed: their records again, the checks gone
        }

        // The drivers to build the pack from now: newer ones in place of old, the rest as they are, in the
        // driver pack window with that source, to look over and make under the same name. A pack made as one of a
        // split set is rebuilt with its whole set (picked again as one, split again the same way): alone, its PC
        // lists would pick every other pack's drivers too.
        // 드라이버 추가: the pack (a split pack: its whole set) in the pack window with its INFs ticked at their versions, for PC
        // lists or INFs to be added, then made again under its name. No update check: an INF still at its path in the source
        // (a copy elsewhere too) is ticked as it is; only those the source no longer has there (another SDIO release) are
        // looked for as 새 버전 확인 does. INFs picked for the pack's PC lists are picked again for them, as 다시 만들기 does.
        // pcs / infs: PC lists (.drvlist) or an INF list (.drvsel) chosen first, added on top of the pack's ticks
        // in the pack window (new PC lists go into the pack's record with its own).
        async void AddDrivers(bool pcs = false, bool infs = false)
        {
            var m = Selected();
            if (m == null) return;
            string[] morePcs = null;
            string moreInfs = null;
            if (pcs)
                using (var dlg = new OpenFileDialog { Title = T("PC 장치 목록 (여러 개 고를 수 있음)"), Multiselect = true,
                                                     Filter = string.Format(T("장치 목록 (*{0})|*{0}"), DriverService.DeviceListExt), InitialDirectory = DriverService.LastListFolder })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    morePcs = dlg.FileNames;
                    DriverService.RememberListFolder(morePcs[0]);
                }
            if (infs)
                using (var dlg = new OpenFileDialog { Title = T("지금 체크에 더할 드라이버 목록"), Filter = string.Format(T("드라이버 목록 (*{0})|*{0}"), DriverService.SelectionExt),
                                                     InitialDirectory = DriverService.SelectionFolder })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    moreInfs = dlg.FileName;
                }
            string src = _src.Trim().Trim('"');
            if (!DriverService.SourceExists(src)) { _summary.Text = T("드라이버를 찾을 소스가 없습니다: ") + src; _dot.Failed = true; return; }
            var set = DriverService.SetOf(m, _all);
            var withPcs = set.FirstOrDefault(p => p.PcLists > 0);
            Action<string> log = line => BeginInvoke((Action)(() => Log("  " + line)));
            var paths = new List<string>();
            int kept = 0, replaced = 0, missing = 0;
            string sel;
            string[] pcFiles = null;
            SetBusy(true, T("팩의 드라이버를 소스에서 찾는 중..."));
            Log(string.Format(T("드라이버 추가: {0} ↔ {1}"), m.Split > 0 ? m.Set + string.Format(T(" (팩 {0}개 한 벌)"), set.Count) : Path.GetFileName(m.File), src));
            try
            {
                List<InfRecord> records;
                using (var reading = Reading()) records = await Task.Run(() => ReadSource(src, reading.Progress));
                var here = new HashSet<string>(records.Select(r => r.Path), StringComparer.OrdinalIgnoreCase);
                foreach (var p in set)
                {
                    var entries = p.Infs.Where(e => p.PcLists == 0 || !e.FromPcs).ToList();
                    var asIs = entries.Select(e => e.SourcePath).ToList();
                    var fits = DriverService.Rebase(asIs, here) ?? asIs;   // the same source at another path
                    var gone = new HashSet<PackEntry>();
                    for (int i = 0; i < entries.Count; i++)
                        if (here.Contains(fits[i])) { paths.Add(fits[i]); kept++; } else gone.Add(entries[i]);
                    if (gone.Count == 0) continue;
                    var pack = p;
                    var updates = await Task.Run(() => DriverService.CheckPack(pack, src, log, records));
                    foreach (var u in updates.Where(u => gone.Contains(u.Entry)))
                    {
                        gone.Remove(u.Entry);
                        if (u.Paths.Count == 0) { missing++; Log(T("  소스에 없어 빠짐: ") + u.Entry.SourcePath); continue; }
                        replaced++;
                        paths.AddRange(u.Paths);
                        Log("  " + u.Entry.SourcePath + " → " + string.Join(", ", u.Paths));
                    }
                    foreach (var e in gone) { missing++; Log(T("  소스에 없어 빠짐: ") + e.SourcePath); }
                }
                sel = DriverService.RebuildSelection(src, paths);
                if (withPcs != null) pcFiles = DriverService.ExtractPcLists(withPcs.File);
            }
            catch (Exception ex) { SetBusy(false, ""); Log(T("팩의 드라이버를 찾지 못했습니다: ") + ex.Message); OpenLog(true); _dot.Failed = true; return; }
            SetBusy(false, "");
            Log(string.Format(T("  그대로 {0}개, 소스에서 경로가 바뀌어 대신한 것 {1}개, 없어서 빠진 것 {2}개"), kept, replaced, missing)
                + (withPcs != null ? string.Format(T(", PC 목록 {0}개로 다시 고름"), pcFiles.Length) : ""));
            _summary.Text = missing > 0 ? string.Format(T("드라이버 {0}개는 소스에 없어 빠집니다(로그 참고)."), missing) : T("드라이버팩 창에서 PC 목록이나 INF를 더한 뒤 '팩 만들기'를 누르세요.");
            _dot.Failed = missing > 0;
            string target = m.Split > 0 ? Path.Combine(Path.GetDirectoryName(m.File), m.Set + Path.GetExtension(m.File)) : m.File;
            if (morePcs != null) { pcFiles = (pcFiles ?? new string[0]).Concat(morePcs).ToArray(); Log(string.Format(T("  더할 PC 목록 {0}개"), morePcs.Length)); }
            if (moreInfs != null) Log(T("  더할 INF 목록: ") + Path.GetFileName(moreInfs));
            _packWindow.Rebuild(sel, target, pcFiles, withPcs != null ? withPcs.PickMode : m.PickMode, m.Split, m.Split > 0 ? set.Select(p => p.File).ToArray() : null, moreInfs);
        }

        async void Rebuild()
        {
            var m = Selected();
            if (m == null) return;
            var r = ResultOf(m);
            if (r == null) { _summary.Text = T("먼저 '새 버전 확인'으로 소스와 비교하세요."); _dot.Failed = true; return; }
            var set = DriverService.SetOf(m, _all);
            string how = m.Split == 1 ? T("장치 종류별") : T("원본 팩별");
            if (m.Split > 0 && Dark.Message(this, string.Format(T("이 팩은 '{0}'으로 {1}로 나눠 만든 팩 {2}개 중 하나입니다.\n한 벌을 통째로 다시 고른 뒤 같은 방식으로 나눠 만듭니다.\n\n{3}{4}"),
                                                             m.Set, how, set.Count, string.Join("\n", set.Take(12).Select(p => Path.GetFileName(p.File))), set.Count > 12 ? "\n..." : ""),
                                             Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            // INFs picked for the PC lists are picked again for them; the update check decides only the rest,
            // so the set's other packs with INFs ticked by hand are checked against the same source first.
            var manual = new List<PackUpdate>();
            foreach (var p in set)
            {
                bool fromPcs = p.PcLists > 0;
                if (!p.Infs.Any(e => !fromPcs || !e.FromPcs)) continue;
                var pr = ResultOf(p);
                if (pr == null || !string.Equals(pr.Source, r.Source, StringComparison.OrdinalIgnoreCase))
                {
                    SetBusy(true, T("한 벌의 다른 팩을 소스와 비교하는 중: ") + Path.GetFileName(p.File));
                    try
                    {
                        List<InfRecord> records;
                        using (var reading = Reading()) records = await Task.Run(() => ReadSource(r.Source, reading.Progress));
                        var updates = await Task.Run(() => DriverService.CheckPack(p, r.Source, line => BeginInvoke((Action)(() => Log("  " + line))), records));
                        _results[p.File] = pr = new Result { Updates = updates, Source = r.Source, At = DateTime.Now };
                    }
                    catch (Exception ex) { Log(Path.GetFileName(p.File) + T(": 비교하지 못했습니다: ") + ex.Message); OpenLog(true); SetBusy(false, ""); return; }
                    SetBusy(false, "");
                }
                manual.AddRange(pr.Updates.Where(u => !fromPcs || !u.Entry.FromPcs));
            }
            var withPcs = set.FirstOrDefault(p => p.PcLists > 0);
            bool pcs = withPcs != null;
            int missing = manual.Count(u => u.Paths.Count == 0);
            if (missing > 0 && Dark.Message(this, string.Format(T("INF {0}개는 이 소스에 없어서 다시 만든 팩에서 빠집니다.\n(일부 ID만 없는 것은 남은 ID로 만듭니다)\n\n계속할까요?"), missing),
                                            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            string sel;
            string[] pcFiles = null;
            try
            {
                sel = DriverService.RebuildSelection(r.Source, manual);
                if (pcs) pcFiles = DriverService.ExtractPcLists(withPcs.File);
            }
            catch (Exception ex) { Log(T("다시 만들 목록을 만들지 못했습니다: ") + ex.Message); OpenLog(true); return; }
            int byHand = manual.SelectMany(u => u.Paths).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            Log(string.Format(T("다시 만들기{0}: {1}{2}"), m.Split > 0 ? string.Format(T(" (팩 {0}개 한 벌, {1})"), set.Count, how) : "",
                              pcs ? string.Format(T("PC 목록 {0}개로 새 소스에서 다시 고르고, "), pcFiles.Length) : "",
                              string.Format(T("손으로 고른 INF는 새 버전 확인 결과로 {0}개를 체크합니다"), byHand)));
            string target = m.Split > 0 ? Path.Combine(Path.GetDirectoryName(m.File), m.Set + Path.GetExtension(m.File)) : m.File;
            _packWindow.Rebuild(sel, target, pcs ? pcFiles : null, pcs ? withPcs.PickMode : m.PickMode, m.Split, m.Split > 0 ? set.Select(p => p.File).ToArray() : null);
        }

        // Records for packs made without one, so they show here: each INF's source path is looked up in the
        // source to compare with (else the last one used), or left out when the user says so.
        async void AddRecords()
        {
            string[] files;
            using (var dlg = new OpenFileDialog { Title = T("기록을 만들 드라이버팩"), Multiselect = true, Filter = T("드라이버 팩 (*.7z;*.zip)|*.7z;*.zip"),
                                                  InitialDirectory = Directory.Exists(_dir) ? _dir : "" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                files = dlg.FileNames;
            }
            string src = _src.Trim().Trim('"');
            if (!DriverService.SourceExists(src)) src = DriverService.LastSource;
            if (DriverService.SourceExists(src))
            {
                var answer = Dark.Message(this, string.Format(T("팩을 만든 소스에서 각 INF의 원래 경로를 찾습니다.\n\n소스: {0}\n\n[예] 이 소스로 찾기   [아니요] 소스 없이 만들기\n(다른 소스는 취소하고 오른쪽 '비교할 소스'를 바꾸세요)"), src),
                                          Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.No) src = "";
            }
            else src = "";
            SetBusy(true, T("팩에 기록을 넣는 중..."));
            int made = 0;
            var progress = new DriverService.PackProgress { Step = T("팩에 기록을 넣는 중") };
            var weight = DriverService.Weights(files);
            progress.Start(files.Length, files.Sum(weight));
            using (new ProgressWindow(this, progress, Text, () => OpenLog(true)))
                foreach (var f in files)
                {
                    progress.Begin(Path.GetFileName(f));
                    try
                    {
                        int n = await Task.Run(() => DriverService.AddRecord(f, src, line => BeginInvoke((Action)(() => Log("  " + line)))));
                        Log(string.Format(T("기록을 만들었습니다: {0} (INF {1}개)"), Path.GetFileName(f), n));
                        made++;
                    }
                    catch (Exception ex) { Log(Path.GetFileName(f) + T(": 기록을 만들지 못했습니다: ") + ex.Message); OpenLog(true); }
                    progress.End(Path.GetFileName(f), weight(f), true);
                }
            SetBusy(false, "");
            if (made == 0) return;
            _dir = Path.GetDirectoryName(files[0]);
            Reload();
        }

        // One count of the check (새 버전, 같음, 소스에 없음): a number over its name on a card.
        sealed class StatCard : Control, IOwnPaint
        {
            readonly string _name;
            readonly int _tone;   // 0 new (chip text), 1 plain, 2 warning
            public string Value = "–";
            public StatCard(string name, int tone)
            {
                _name = name;
                _tone = tone;
                AccessibleRole = AccessibleRole.StaticText;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                float k = Wb.K(this);
                AccessibleName = _name + " " + Value;
                g.Clear(Parent != null ? Parent.BackColor : Dark.Panel);
                Wb.Box(g, ClientRectangle, 8 * k, Dark.Card, Dark.Border);
                int pad = (int)(10 * k);
                var flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
                using (var big = Wb.Mono(20))
                    TextRenderer.DrawText(g, Value, big, new Rectangle(pad, pad, Width - 2 * pad, (int)(28 * k)), _tone == 0 ? Dark.ChipText : _tone == 2 ? Dark.WarnText : Dark.Text, flags);
                using (var small = Wb.Ui(this, 12))
                    TextRenderer.DrawText(g, _name, small, new Rectangle(pad, pad + (int)(30 * k), Width - 2 * pad, (int)(18 * k)), Dark.Muted, flags);
            }
        }
    }
}
