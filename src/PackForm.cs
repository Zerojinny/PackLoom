using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    // Driver pack builder: list every INF of a folder or pack file, narrow the list by OS /
    // architecture / device class / provider (combined), tick some, and write the ticked
    // drivers' folders as one .zip/.7z/.wim, or one file per device class or source pack.
    sealed class PackForm : Form
    {
        sealed class GroupItem
        {
            public string Value; public int Count;
            public override string ToString() { return string.Format("{0} ({1})", Value, Count); }
        }

        static readonly string[] GroupNames = { "OS", "아키텍처", "장치 종류", "제공자" };
        static readonly Func<InfSummary, string[]>[] GroupKeys =
        {
            s => s.Os, s => s.Arch, s => new[] { s.Class }, s => new[] { s.Provider },
        };
        static readonly string[] SplitNames = { "한 파일로", "장치 종류별로 나눠서", "원본 팩별로 나눠서" };

        readonly TextBox _source = new TextBox();
        readonly Button _browseFolder = new Button(), _browseFile = new Button(), _load = new Button();
        readonly ListView _list = new ListView();
        readonly CheckedListBox[] _groups = GroupNames.Select(n => new CheckedListBox { CheckOnClick = true, IntegralHeight = false, Dock = DockStyle.Fill }).ToArray();
        readonly Button _pickPcs = new Button();
        readonly ComboBox _pickMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };   // order = PickMode
        readonly Button _all = new Button(), _none = new Button(), _expand = new Button(), _collapse = new Button(), _clearFilter = new Button(), _make = new Button();
        readonly ComboBox _format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox _split = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Label _status = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        readonly TextBox _log = new TextBox();
        List<InfSummary> _rows = new List<InfSummary>();
        bool[] _ticked = new bool[0];   // per row; the list is virtual (tens of thousands of INFs)
        int[] _visible = new int[0];    // rows that pass the filters
        // The list as Device Manager shows it: a header per device class (folds open/closed),
        // then its rows by device name. Entry >= 0 = row, < 0 = header -(h + 1) of _heads.
        int[] _display = new int[0];
        List<KeyValuePair<string, int[]>> _heads = new List<KeyValuePair<string, int[]>>();
        readonly HashSet<string> _open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int _anchor = -1;               // line of the last click, where Ctrl+Shift+click's block starts
        Font _bold;
        string _loadedSource;
        bool _filterQueued;
        string[] _pendingPcs;   // device lists to pick from once the driver list is read
        // Devices of the PC lists picked from (each distinct once), shown under the drivers, and their classes.
        readonly DeviceTree _pcTree;
        readonly Button _clearPcs = new Button { Enabled = false };
        readonly CheckBox _hideAbsent = new CheckBox { Text = "PC에 없는 장치 종류 숨기기", AutoSize = true, Enabled = false };
        readonly Button _pickFiles = new Button(), _mergeLists = new Button();
        readonly Label _infCount = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 3, 3, 3) };
        readonly Label _pcSummary = new Label { AutoSize = true, Margin = new Padding(3, 2, 3, 8) };
        readonly List<PcDevices> _pcs = new List<PcDevices>();
        int _classTotal;   // device classes in the whole source
        List<DeviceInfo> _pcDevices = new List<DeviceInfo>();
        readonly HashSet<string> _pcClasses = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);

        public PackForm(string initialSource)
        {
            Text = "드라이버팩 만들기";
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(1320 * k), (int)(860 * k));
            MinimumSize = new Size((int)(760 * k), (int)(480 * k));
            StartPosition = FormStartPosition.CenterParent;

            // Top bar: the driver source.
            var top = Row(6);
            top.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100);
            top.Controls.Add(new Label { Text = "drvinst / 드라이버팩", AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold), Margin = new Padding(3, 3, 12, 3) }, 0, 0);
            _source.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _source.Text = initialSource;
            top.Controls.Add(_source, 1, 0);
            Setup(_browseFolder, "폴더...", () =>
            {
                using (var f = new FolderBrowserDialog { Description = "드라이버 폴더 (안의 .zip/.7z/.wim 포함)", SelectedPath = DriverService.BrowseStart(_source.Text) })
                    if (f.ShowDialog(this) == DialogResult.OK) { _source.Text = f.SelectedPath; LoadList(); }
            });
            Setup(_browseFile, "팩 파일...", () =>
            {
                using (var f = new OpenFileDialog { Title = "드라이버 팩", Filter = "드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim", InitialDirectory = DriverService.BrowseStart(_source.Text) })
                    if (f.ShowDialog(this) == DialogResult.OK) { _source.Text = f.FileName; LoadList(); }
            });
            Setup(_load, "다시 읽기", LoadList);
            top.Controls.Add(_browseFolder, 2, 0);
            top.Controls.Add(_browseFile, 3, 0);
            top.Controls.Add(_load, 4, 0);
            _infCount.ForeColor = Dark.Good;
            top.Controls.Add(_infCount, 5, 0);

            // Filter lists: values checked in one list are OR'ed, lists are AND'ed (10/11 + x64 =
            // drivers for both); the counts follow the other lists' filters.
            for (int g = 0; g < GroupNames.Length; g++) _groups[g].ItemCheck += delegate { QueueFilter(); };   // fires before the check changes

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            // Virtual list with its own check images: setting Checked on 50k real items hangs the window.
            _list.VirtualMode = true;
            _list.StateImageList = CheckImages((int)(16 * k));
            _list.BorderStyle = BorderStyle.None;
            Dark.DrawHeader(_list);
            _bold = new Font(Font, FontStyle.Bold);
            _list.RetrieveVirtualItem += (s, e) =>
            {
                // The list can ask for an old index while VirtualListSize catches up with a shorter _display.
                if (e.ItemIndex >= _display.Length) { e.Item = new ListViewItem(new[] { "", "", "", "", "", "" }); return; }
                int entry = _display[e.ItemIndex];
                if (entry < 0)
                {
                    var h = _heads[-entry - 1];
                    int ticked = h.Value.Count(i => _ticked[i]);
                    e.Item = new ListViewItem(new[] { (_open.Contains(h.Key) ? "▼ " : "▶ ") + h.Key + " (" + h.Value.Length + ")", "", "", "", "", "" })
                    { StateImageIndex = ticked == 0 ? 0 : ticked == h.Value.Length ? 1 : 2, Font = _bold };
                    return;
                }
                var r = _rows[entry];
                e.Item = new ListViewItem(new[]
                {
                    "      " + r.Device, r.Record.Path, r.Provider, r.DriverVer, string.Join(", ", r.Os), string.Join(", ", r.Arch),
                }) { StateImageIndex = _ticked[entry] ? 1 : 0 };
            };
            // Box = tick (a header ticks its whole class); a header's text folds it open/closed.
            _list.MouseClick += (s, e) =>
            {
                var hit = _list.HitTest(e.Location);
                if (hit.Item == null) return;
                int at = hit.Item.Index;
                // Ctrl+Shift+click: tick every line from the last clicked one to here.
                if (ModifierKeys == (Keys.Control | Keys.Shift) && _anchor >= 0 && _anchor < _display.Length)
                    Toggle(RowsOf(Enumerable.Range(Math.Min(_anchor, at), Math.Abs(_anchor - at) + 1)));
                else if (hit.Location == ListViewHitTestLocations.StateImage) Toggle(RowsOf(new[] { at }));
                else if (_display[at] < 0) { Fold(at, null); return; }   // Fold sets the anchor at the header's new line
                _anchor = at;
            };
            _list.KeyDown += (s, e) =>
            {
                var sel = _list.SelectedIndices.Cast<int>().ToArray();
                if (sel.Length == 0) return;
                if (e.KeyCode == Keys.Space) Toggle(RowsOf(sel));
                else if ((e.KeyCode == Keys.Right || e.KeyCode == Keys.Left || e.KeyCode == Keys.Enter) && _display[sel[0]] < 0)
                    Fold(sel[0], e.KeyCode == Keys.Enter ? (bool?)null : e.KeyCode == Keys.Right);
                else return;
                e.Handled = true;
            };
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            _list.Columns.Add("장치 종류 / 장치", (int)(300 * k));
            _list.Columns.Add("INF", (int)(300 * k));
            _list.Columns.Add("제공자", (int)(140 * k));
            _list.Columns.Add("날짜, 버전", (int)(160 * k));
            _list.Columns.Add("OS", (int)(110 * k));
            _list.Columns.Add("아키텍처", (int)(90 * k));

            _pcTree = new DeviceTree(k);
            Dark.DrawHeader(_pcTree);
            _hideAbsent.CheckedChanged += delegate { ApplyFilter(); };

            // Left sidebar: PC lists, how to pick, what to show, filters.
            Setup(_pickPcs, "PC 목록 폴더로 고르기...", () => { var d = PickFolder("PC 장치 목록(*" + DriverService.DeviceListExt + ") 폴더"); if (d != null) PickForPcs(DriverService.DeviceListFiles(d).ToArray()); });
            _pickPcs.Tag = Dark.AccentTag;
            _pickPcs.Dock = DockStyle.Fill;
            Setup(_pickFiles, "파일...", () => PickForPcs(null));
            Setup(_mergeLists, "병합...", MergeLists);
            Setup(_clearPcs, "지우기", ClearPcDevices);
            var pcButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = false };
            pcButtons.Controls.AddRange(new Control[] { _pickFiles, _mergeLists, _clearPcs });
            _pickMode.Items.AddRange(new object[] { "장치별 최적 1개", "설치된 버전 (없으면 최적)", "같은 장치용 전부" });
            _pickMode.SelectedIndex = 0;
            _pickMode.Dock = DockStyle.Fill;
            Setup(_clearFilter, "조건 지우기", () =>
            {
                foreach (var lb in _groups)
                    foreach (int j in lb.CheckedIndices.Cast<int>().ToList()) lb.SetItemChecked(j, false);
            });
            var side = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(10 * k)) };
            Action<Control, SizeType> add = (c, st) => { side.RowStyles.Add(st == SizeType.Percent ? new RowStyle(SizeType.Percent, 25) : new RowStyle(SizeType.AutoSize)); side.Controls.Add(c, 0, side.RowStyles.Count - 1); };
            add(Caption("PC 목록"), SizeType.AutoSize);
            _pcSummary.MaximumSize = new Size((int)(230 * k), 0);
            add(_pcSummary, SizeType.AutoSize);
            add(_pickPcs, SizeType.AutoSize);
            add(pcButtons, SizeType.AutoSize);
            add(Caption("고르는 방식"), SizeType.AutoSize);
            add(_pickMode, SizeType.AutoSize);
            add(Caption("보기"), SizeType.AutoSize);
            add(_hideAbsent, SizeType.AutoSize);
            add(_clearFilter, SizeType.AutoSize);
            for (int g = 0; g < GroupNames.Length; g++)
            {
                add(Caption(GroupNames[g]), SizeType.AutoSize);
                add(_groups[g], SizeType.Percent);
            }

            // Center: counts and list actions over the driver list.
            Setup(_all, "보이는 것 선택", () => SetVisible(true));
            Setup(_none, "보이는 것 해제", () => SetVisible(false));
            Setup(_expand, "모두 펼치기", () => { _open.UnionWith(_heads.Select(h => h.Key)); BuildDisplay(); });
            Setup(_collapse, "모두 접기", () => { _open.Clear(); BuildDisplay(); });
            var listBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0), Padding = new Padding(4) };
            _status.Margin = new Padding(3, 8, 16, 3);
            listBar.Controls.AddRange(new Control[] { _status, _expand, _collapse, _all, _none });
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            center.Controls.Add(listBar, 0, 0);
            center.Controls.Add(_list, 0, 1);

            // Right: the PC lists' devices by class, then the log.
            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.WordWrap = false;
            _log.Font = new Font("Consolas", Font.Size);
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(10 * k)) };
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            right.Controls.Add(Caption("PC 장치 · 종류별"), 0, 0);
            right.Controls.Add(_pcTree, 0, 1);
            right.Controls.Add(Caption("로그"), 0, 2);
            right.Controls.Add(_log, 0, 3);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260 * k));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330 * k));
            body.Controls.Add(side, 0, 0);
            body.Controls.Add(center, 1, 0);
            body.Controls.Add(right, 2, 0);
            side.BackColor = right.BackColor = Dark.Panel;

            // Bottom bar: how to write the pack.
            // .7z first: zip compresses each file alone, so a pack of many similar driver versions
            // comes out several times larger than the solid 7z it came from (SDIO: 393 MB -> 4.3 GB).
            _format.Items.AddRange(new object[] { ".7z (작게, 권장)", ".zip (호환 좋음, 비슷한 드라이버가 많으면 몇 배 커짐)", ".wim (압축 안 함)" });
            _format.SelectedIndex = 0;
            _format.DropDownWidth = (int)(330 * k);
            _format.Width = (int)(150 * k);
            _split.Items.AddRange(SplitNames);
            _split.SelectedIndex = 0;
            _split.Width = (int)(170 * k);
            Setup(_make, "만들기...", Make);
            _make.Tag = Dark.AccentTag;
            var bottom = Row(5);
            bottom.ColumnStyles[3] = new ColumnStyle(SizeType.Percent, 100);
            bottom.Controls.Add(new Label { Text = "형식", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted }, 0, 0);
            bottom.Controls.Add(_format, 1, 0);
            bottom.Controls.Add(_split, 2, 0);
            bottom.Controls.Add(_make, 4, 0);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(top, 0, 0);
            root.Controls.Add(body, 0, 1);
            root.Controls.Add(bottom, 0, 2);
            top.BackColor = bottom.BackColor = Dark.Panel;
            top.Padding = bottom.Padding = new Padding((int)(8 * k));
            Controls.Add(root);
            Dark.Apply(this);
            Shown += delegate { if (DriverService.SourceExists(_source.Text.Trim().Trim('"'))) LoadList(); };
            UpdatePcSummary();
            UpdateStatus();
        }

        static void Setup(Button b, string text, Action onClick)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Click += delegate { onClick(); };
        }

        async void LoadList()
        {
            string src = _source.Text.Trim().Trim('"');
            if (!DriverService.SourceExists(src))
            {
                MessageBox.Show(this, "드라이버 폴더나 팩 파일(.zip/.7z/.wim)을 고르세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetBusy(true, "INF 목록 읽는 중...");
            try
            {
                var errors = new List<string>();
                var rows = await Task.Run(() => DriverService.ListRecords(src, errors).Select(DriverService.Summarize)
                                                .OrderBy(s => s.Record.Path, StringComparer.OrdinalIgnoreCase).ToList());
                foreach (var e in errors) Log("건너뜀(읽을 수 없는 팩): " + e);
                _visible = new int[0];
                BuildDisplay();   // empty the list before its rows change under it
                _rows = rows;
                _loadedSource = src;
                DriverService.RememberSource(src);
                _ticked = new bool[rows.Count];
                _classTotal = rows.Select(r => r.Class).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                _infCount.Text = string.Format("INF {0:N0}개", rows.Count);
                for (int g = 0; g < _groups.Length; g++)
                {
                    _groups[g].Items.Clear();
                    _groups[g].Items.AddRange(rows.SelectMany(r => GroupKeys[g](r).Distinct(StringComparer.OrdinalIgnoreCase)).GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => g == 0 ? DriverService.OsOrder(x.Key) : 0).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(x => (object)new GroupItem { Value = x.Key, Count = x.Count() }).ToArray());
                }
                ApplyFilter();
                Log(string.Format("{0}: INF {1}개", src, rows.Count));
                SetBusy(false, "");
                if (_pendingPcs != null) { var p = _pendingPcs; _pendingPcs = null; PickForPcs(p); }
            }
            catch (Exception ex)
            {
                Log("목록을 읽지 못했습니다: " + ex.Message);
                SetBusy(false, "");
            }
        }

        // Tick the drivers for the devices in some PCs' device lists (drvinst collect / 이 PC 장치
        // 목록 저장), each PC matched against its own Windows; adds to the ticks already there.
        // files == null: ask for them.
        async void PickForPcs(string[] files)
        {
            if (_rows.Count == 0) { MessageBox.Show(this, "먼저 드라이버 목록을 읽으세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (files == null)
                using (var dlg = new OpenFileDialog
                {
                    Title = "PC 장치 목록 (여러 개 고를 수 있음)", Multiselect = true,
                    Filter = string.Format("장치 목록 (*{0})|*{0}", DriverService.DeviceListExt), InitialDirectory = DriverService.LastListFolder,
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    files = dlg.FileNames;
                    DriverService.RememberListFolder(files[0]);
                }
            if (files.Length == 0) { Log("장치 목록 파일(*" + DriverService.DeviceListExt + ")이 없습니다."); return; }
            var mode = (PickMode)_pickMode.SelectedIndex;
            var records = _rows.Select(r => r.Record).ToList();
            SetBusy(true, "PC 장치에 맞는 드라이버 찾는 중...");
            try
            {
                var lines = new List<string>();
                var pcs = await Task.Run(() => DriverService.LoadDeviceLists(files, lines.Add));
                var picked = await Task.Run(() => DriverService.PickForPcs(records, pcs, mode, lines.Add));
                foreach (var l in lines) Log(l);
                int added = picked.Count(i => !_ticked[i]);
                foreach (int i in picked) _ticked[i] = true;   // classes stay folded; their headers show the ticks
                _pcs.AddRange(pcs);
                _pcDevices = DriverService.DistinctDevices(_pcDevices.Concat(pcs.SelectMany(p => p.Devices)));
                bool guessed;
                _pcClasses.UnionWith(_pcDevices.Select(d => DriverService.DeviceClass(d, out guessed)));
                _pcClasses.Remove(DriverService.OtherDevicesClass);   // unknown class: shows no drivers of its own
                _pcTree.SetDevices(_pcDevices);
                _hideAbsent.Enabled = _clearPcs.Enabled = true;
                ApplyFilter();
                UpdatePcSummary();
                Log(string.Format("목록 {0}개 ({1}): INF {2}개 선택, 그중 새로 {3}개", pcs.Count, _pickMode.SelectedItem, picked.Count, added));
            }
            catch (Exception ex)
            {
                Log("PC 목록으로 고르지 못했습니다: " + ex.Message);
            }
            SetBusy(false, "");
        }

        // Forget the PC lists' devices (the ticks they made stay).
        void ClearPcDevices()
        {
            _pcDevices = new List<DeviceInfo>();
            _pcs.Clear();
            UpdatePcSummary();
            _pcClasses.Clear();
            _pcTree.SetDevices(_pcDevices);
            _hideAbsent.Enabled = _clearPcs.Enabled = false;
            if (_hideAbsent.Checked) _hideAbsent.Checked = false;   // refilters
            else ApplyFilter();
            Log("PC 장치 목록을 지웠습니다 (체크한 드라이버는 그대로).");
        }

        // From the device list window: pick now, or once the driver list is read.
        public void PickWhenLoaded(string[] files)
        {
            if (_rows.Count > 0) { PickForPcs(files); return; }
            _pendingPcs = files;
            Log(string.Format("드라이버 목록을 읽으면 PC 장치 목록 {0}개로 고릅니다.", files.Length));
            if (DriverService.SourceExists(_source.Text.Trim().Trim('"'))) LoadList();
        }

        string PickFolder(string description)
        {
            using (var f = new FolderBrowserDialog { Description = description, SelectedPath = DriverService.LastListFolder })
            {
                if (f.ShowDialog(this) != DialogResult.OK) return null;
                DriverService.RememberListFolder(f.SelectedPath);
                return f.SelectedPath;
            }
        }

        // One list per Windows and model, written to <folder>\merged (not read back by the folder pick).
        async void MergeLists()
        {
            var dir = PickFolder("병합할 PC 장치 목록(*" + DriverService.DeviceListExt + ") 폴더, 결과는 그 안의 merged 폴더");
            if (dir == null) return;
            SetBusy(true, "장치 목록 병합 중...");
            try
            {
                var lines = new List<string>();
                var outDir = Path.Combine(dir, "merged");
                var written = await Task.Run(() => DriverService.MergeListFiles(DriverService.DeviceListFiles(dir), outDir, lines.Add));
                foreach (var l in lines) Log(l);
                Log(string.Format("목록 {0}개를 병합해 {1}에 저장했습니다.", written, outDir));
            }
            catch (Exception ex) { Log("장치 목록을 병합하지 못했습니다: " + ex.Message); }
            SetBusy(false, "");
        }

        void SetVisible(bool tick)
        {
            foreach (int i in _visible) _ticked[i] = tick;
            _list.Invalidate();
            UpdateStatus();
        }

        void QueueFilter()
        {
            if (_filterQueued) return;
            _filterQueued = true;
            BeginInvoke((Action)(() => { _filterQueued = false; ApplyFilter(); }));
        }

        // Show the rows that pass every filter list; recount each list's values over the rows
        // that pass the other lists (what checking that value would show).
        void ApplyFilter()
        {
            var keys = _groups.Select(lb => new HashSet<string>(lb.CheckedItems.Cast<GroupItem>().Select(x => x.Value), StringComparer.OrdinalIgnoreCase)).ToArray();
            var counts = _groups.Select(lb => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)).ToArray();
            var visible = new List<int>();
            // Ticked drivers' classes stay: an APO or filter INF is picked for a device of another class.
            HashSet<string> shown = null;
            if (_hideAbsent.Checked && _pcClasses.Count > 0)
            {
                shown = new HashSet<string>(_pcClasses, _pcClasses.Comparer);
                for (int i = 0; i < _rows.Count; i++) if (_ticked[i]) shown.Add(_rows[i].Class);
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                if (shown != null && !shown.Contains(_rows[i].Class)) continue;
                var values = GroupKeys.Select(f => f(_rows[i])).ToArray();
                int fails = 0, failed = -1;
                for (int g = 0; g < values.Length; g++)
                    if (keys[g].Count > 0 && !values[g].Any(keys[g].Contains)) { fails++; failed = g; }
                if (fails == 0) visible.Add(i);
                for (int g = 0; g < values.Length; g++)
                    if (fails == 0 || (fails == 1 && failed == g))
                        foreach (var v in values[g].Distinct(StringComparer.OrdinalIgnoreCase)) { int n; counts[g].TryGetValue(v, out n); counts[g][v] = n + 1; }
            }
            for (int g = 0; g < _groups.Length; g++)
            {
                foreach (GroupItem item in _groups[g].Items) { int n; counts[g].TryGetValue(item.Value, out n); item.Count = n; }
                _groups[g].Invalidate();
            }
            _visible = visible.ToArray();
            BuildDisplay();
            UpdateStatus();
        }

        // Headers per device class (by name), each followed by its rows when open.
        void BuildDisplay()
        {
            // The list asks for items (RetrieveVirtualItem) inside SelectedIndices.Clear and while
            // VirtualListSize changes: clear first, then swap _heads and _display together.
            var heads = _visible.GroupBy(i => _rows[i].Class, StringComparer.OrdinalIgnoreCase)
                // Classes with devices first, then the ones Device Manager knows, then by name:
                // "(없음)" and unregistered classes of library INFs sink to the end.
                .OrderBy(g => !g.Any(i => _rows[i].HasDevices)).ThenBy(g => !_rows[g.First()].ClassKnown)
                .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => new KeyValuePair<string, int[]>(g.Key, g.OrderBy(i => !_rows[i].HasDevices).ThenBy(i => _rows[i].Device, StringComparer.CurrentCultureIgnoreCase)
                                                                     .ThenBy(i => _rows[i].Record.Path, StringComparer.OrdinalIgnoreCase).ToArray()))
                .ToList();
            var display = new List<int>();
            for (int h = 0; h < heads.Count; h++)
            {
                display.Add(-(h + 1));
                if (_open.Contains(heads[h].Key)) display.AddRange(heads[h].Value);
            }
            _list.SelectedIndices.Clear();   // while the old indices still mean something
            _heads = heads;
            _display = display.ToArray();
            _anchor = -1;   // its line number means another line now
            _list.VirtualListSize = _display.Length;
            _list.Invalidate();
        }

        // Open/close (null = flip) the header at list index, keeping it selected.
        void Fold(int index, bool? open)
        {
            int h = -_display[index] - 1;
            string key = _heads[h].Key;
            if (open ?? !_open.Contains(key)) _open.Add(key); else _open.Remove(key);
            BuildDisplay();
            int at = Array.IndexOf(_display, -(h + 1));
            _anchor = at;
            _list.SelectedIndices.Add(at);
            _list.FocusedItem = _list.Items[at];
            _list.EnsureVisible(at);
        }

        // List indices -> rows; a header stands for its whole (filtered) class.
        int[] RowsOf(IEnumerable<int> indices)
        {
            return indices.SelectMany(x => _display[x] >= 0 ? new[] { _display[x] } : _heads[-_display[x] - 1].Value).Distinct().ToArray();
        }

        // Click on a row's box, or Space on the selected rows: tick them all unless all are ticked.
        void Toggle(int[] rows)
        {
            bool tick = !rows.All(i => _ticked[i]);
            foreach (int i in rows) _ticked[i] = tick;
            _list.Invalidate();
            UpdateStatus();
        }

        // Unchecked, checked, mixed (part of a class ticked), drawn for the dark list.
        static ImageList CheckImages(int size)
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
                        using (var pen = new Pen(Dark.Border2, Math.Max(1, size / 12f))) g.DrawRectangle(pen, box);
                    else
                    {
                        using (var fill = new SolidBrush(Dark.Accent)) g.FillRectangle(fill, box);
                        using (var pen = new Pen(Dark.OnAccent, Math.Max(1.5f, size / 8f)))
                            if (state == 1) g.DrawLines(pen, new[] { new PointF(box.Left + box.Width * .2f, box.Top + box.Height * .52f), new PointF(box.Left + box.Width * .42f, box.Top + box.Height * .74f), new PointF(box.Left + box.Width * .8f, box.Top + box.Height * .3f) });
                            else g.DrawLine(pen, box.Left + box.Width * .25f, box.Top + box.Height / 2f, box.Right - box.Width * .25f, box.Top + box.Height / 2f);
                    }
                }
                images.Images.Add(bmp);
            }
            return images;
        }
        // "PC 49대 · 사양 2종", then the PCs per hardware model and the distinct devices.
        void UpdatePcSummary()
        {
            if (_pcs.Count == 0) { _pcSummary.Text = "아직 없음. PC 목록(.drvlist)으로 고르면 여기에 나옵니다."; _pcSummary.ForeColor = Dark.Muted; return; }
            var models = _pcs.GroupBy(p => p.Profile ?? "사양 키 없음")
                             .Select(g => new { Key = g.Key, Count = g.SelectMany(DriverService.ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).Count() })
                             .OrderByDescending(m => m.Count).ToList();
            int pcs = _pcs.SelectMany(DriverService.ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            _pcSummary.ForeColor = Dark.Text;
            _pcSummary.Text = string.Format("PC {0}대 · 사양 {1}종\r\n{2}{3}\r\n서로 다른 장치 {4}개", pcs, models.Count,
                string.Join("\r\n", models.Take(4).Select(m => string.Format("  {0}  {1}대", m.Key.Length > 8 ? m.Key.Substring(0, 6) + "…" : m.Key, m.Count))),
                models.Count > 4 ? string.Format("\r\n  외 {0}종", models.Count - 4) : "", _pcDevices.Count);
        }

        // A one-row bar of n auto-sized columns.
        static TableLayoutPanel Row(int n)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = n, Margin = new Padding(0) };
            for (int i = 0; i < n; i++) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return row;
        }

        static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Dark.Muted, Margin = new Padding(3, 12, 3, 4), Tag = Dark.CaptionTag };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Dark.TitleBar(this);
        }

        List<InfSummary> Ticked()
        {
            return Enumerable.Range(0, _rows.Count).Where(i => _ticked[i]).Select(i => _rows[i]).ToList();
        }

        void UpdateStatus()
        {
            // Ticks survive filter changes (combine several filtered picks); say when some are hidden.
            int ticked = _ticked.Count(t => t), shown = _visible.Count(i => _ticked[i]);
            _status.Text = string.Format("종류 {0} / {1}   ·   선택 {2} INF{3}   ·   표시 {4:N0} / {5:N0}", _heads.Count, _classTotal, ticked,
                                         ticked > shown ? string.Format(" (안 보이는 것 {0}개 포함)", ticked - shown) : "", _visible.Length, _rows.Count);
            _make.Text = ticked > 0 ? string.Format("만들기  ·  INF {0}개", ticked) : "만들기...";
        }

        async void Make()
        {
            var picked = Ticked();
            if (picked.Count == 0) { MessageBox.Show(this, "드라이버를 하나 이상 체크하세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string ext = ((string)_format.SelectedItem).Split(' ')[0], src = _loadedSource;
            int mode = _split.SelectedIndex;
            string file;
            using (var dlg = new SaveFileDialog
            {
                Title = mode == 0 ? "만들 드라이버팩" : "만들 드라이버팩 (이름 뒤에 _<장치 종류/팩 이름>이 붙습니다)",
                Filter = string.Format("드라이버 팩 (*{0})|*{0}", ext), FileName = "drivers" + ext, OverwritePrompt = mode == 0,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            // Output file -> INF paths.
            var jobs = mode == 0 ? new Dictionary<string, List<string>> { { file, picked.Select(s => s.Record.Path).ToList() } }
                : picked.GroupBy(s => mode == 1 ? s.Class : SourcePack(s.Record.Path), StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "_" + SafeName(g.Key) + ext),
                                      g => g.Select(s => s.Record.Path).ToList(), StringComparer.OrdinalIgnoreCase);
            if (mode != 0)
            {
                var existing = jobs.Keys.Where(File.Exists).ToList();
                if (existing.Count > 0 && MessageBox.Show(this, string.Format("이미 있는 파일 {0}개를 덮어씁니다:\n{1}", existing.Count,
                        string.Join("\n", existing.Take(10).Select(Path.GetFileName))), Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                    return;
            }
            SetBusy(true, "드라이버팩 만드는 중...");
            int failed = 0;
            foreach (var job in jobs)
            {
                Log(string.Format("{0}: INF {1}개", Path.GetFileName(job.Key), job.Value.Count));
                try
                {
                    await Task.Run(() => DriverService.BuildDriverPack(src, job.Value, job.Key, line => BeginInvoke((Action)(() => Log("  " + line)))));
                }
                catch (Exception ex)
                {
                    failed++;
                    Log("  실패: " + ex.Message);
                }
            }
            SetBusy(false, "");
            Log(string.Format("드라이버팩 {0}개 중 {1}개 만듦", jobs.Count, jobs.Count - failed));
        }

        // "sub/DP_LAN.7z|x/a.inf" -> "DP_LAN"; a loose INF -> the source folder's name.
        string SourcePack(string path)
        {
            int sep = path.IndexOf(DriverService.PackSep);
            string pack = sep >= 0 ? path.Substring(0, sep) : Directory.Exists(_loadedSource) ? _loadedSource.TrimEnd('\\') : _loadedSource;
            return Path.GetFileNameWithoutExtension(pack.Replace('/', '\\'));
        }

        static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Trim().Length > 0 ? s.Trim() : "_";
        }

        void SetBusy(bool busy, string status)
        {
            foreach (var c in new Control[] { _source, _browseFolder, _browseFile, _load, _pickPcs, _pickFiles, _mergeLists, _pickMode, _all, _none, _expand, _collapse, _format, _split, _make, _list })
                c.Enabled = !busy;
            foreach (var g in _groups) g.Enabled = !busy;
            UseWaitCursor = busy;
            if (busy) _status.Text = status; else UpdateStatus();
        }

        void Log(string text)
        {
            _log.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, text));
        }
    }
    // The driver pack window's dark look (UI 시안 B): flat controls on near-black panels, one amber
    // accent for the main actions and ticks, Windows' dark scrollbars and title bar.
    static class Dark
    {
        public static readonly Color Back = Color.FromArgb(0x0E, 0x10, 0x13), Panel = Color.FromArgb(0x15, 0x18, 0x1C), Field = Color.FromArgb(0x1C, 0x20, 0x26),
            Border = Color.FromArgb(0x2A, 0x30, 0x38), Border2 = Color.FromArgb(0x6B, 0x74, 0x80), Text = Color.FromArgb(0xE6, 0xE9, 0xED),
            Muted = Color.FromArgb(0x9A, 0xA4, 0xAF), Accent = Color.FromArgb(0xE8, 0xA3, 0x3D), OnAccent = Color.FromArgb(0x1A, 0x12, 0x05),
            Good = Color.FromArgb(0x7F, 0xD1, 0xA8), Selected = Color.FromArgb(0x2B, 0x34, 0x40);
        public const string AccentTag = "accent", CaptionTag = "caption";

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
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
            if (root is Form) { root.BackColor = Back; root.ForeColor = Text; }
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
                if (root is ComboBox) ((ComboBox)root).FlatStyle = FlatStyle.Flat;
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
            else if (root is CheckBox) { ((CheckBox)root).FlatStyle = FlatStyle.Flat; ((CheckBox)root).FlatAppearance.BorderColor = Border2; }

            foreach (Control c in root.Controls) Apply(c);
        }

        // Dark column headers and rows: state image (check box) before the first column's text,
        // later columns muted, the selected line a dark highlight instead of the system's white.
        public static void DrawHeader(ListView list)
        {
            list.OwnerDraw = true;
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
                if (e.ColumnIndex == 0 && list.StateImageList != null && item.StateImageIndex >= 0)
                {
                    var img = list.StateImageList.Images[item.StateImageIndex];
                    e.Graphics.DrawImage(img, text.Left + 2, text.Top + (text.Height - img.Height) / 2);
                    text = new Rectangle(text.Left + img.Width + 4, text.Top, text.Width - img.Width - 4, text.Height);
                }
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, item.Font ?? list.Font, Rectangle.Inflate(text, -3, 0), e.ColumnIndex == 0 ? Text : Muted,
                                      TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
            };
        }
    }
}