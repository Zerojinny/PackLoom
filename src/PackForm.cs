using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    // Driver pack builder (UI design F, the inspector): list every INF of a folder or pack file,
    // pick the drivers for PC device lists or tick them by hand, see why each was picked, and
    // write the ticked drivers' folders as one .zip/.7z/.wim, or one file per class or source pack.
    // Top: source, PC lists, pick mode, filters, search. Left: device classes. Center: the PC
    // devices (chosen INF, its ranked candidates) or every INF. Right: the selected INF, the log.
    sealed class PackForm : Form
    {
        sealed class GroupItem
        {
            public string Value; public int Count;
            public override string ToString() { return string.Format("{0} ({1})", Value, Count); }
        }

        static readonly string[] GroupNames = { "OS", "아키텍처", "제공자" };
        static readonly Func<InfSummary, string[]>[] GroupKeys = { s => s.Os, s => s.Arch, s => new[] { s.Provider } };
        static readonly string[] SplitNames = { "한 파일로", "장치 종류별로 나눠서", "원본 팩별로 나눠서" };
        internal static readonly string[] ModeNames = { "장치별 최적 1개", "설치된 버전 (없으면 최적)", "같은 장치용 전부" };   // order = PickMode
        static readonly string[] ModeShort = { "최적 1개", "설치된 버전", "같은 장치용 전부" };   // the top bar's segments

        string _source;
        readonly Button _sourceBtn = new Button(), _pcBtn = new Button(), _filterBtn = new Button(), _themeBtn = new Button(), _logBtn = new Button();
        readonly Button[] _modeBtns = ModeNames.Select(n => new Button()).ToArray();
        readonly ContextMenuStrip _sourceMenu = new ContextMenuStrip(), _pcMenu = new ContextMenuStrip();
        readonly FlowLayoutPanel _chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };   // the filters on, each a button that clears it
        string _chipKey;
        readonly ToolTip _tips = new ToolTip();
        readonly ToolStripMenuItem _clearPcs;
        readonly Button _selBtn = new Button { Text = "목록 ▾" };   // saved driver lists (.drvsel)
        readonly Button _installBtn = new Button(), _toolsBtn = new Button { Text = "도구 ▾" };
        readonly ContextMenuStrip _toolsMenu = new ContextMenuStrip();

        string _rebuildTarget;   // 내 팩 관리's 다시 만들기: the pack Make offers to write

        // 내 팩 관리's 다시 만들기: tick the drivers to build the pack from (a driver list, its source read
        // first when it is another), and offer the pack's own name when it is made.
        // pcFiles: the pack's own PC lists (null: none), picked again with its pick mode after the ticks.
        internal void Rebuild(string selectionFile, string pack, string[] pcFiles, PickMode mode)
        {
            _rebuildTarget = pack;
            string ext = Path.GetExtension(pack).ToLowerInvariant();
            int f = _format.Items.Cast<string>().ToList().FindIndex(x => x.StartsWith(ext + " ", StringComparison.Ordinal));
            if (f >= 0) _format.SelectedIndex = f;
            _split.SelectedIndex = 0;
            Activate();
            if (pcFiles != null)
            {
                if (_pcs.Count > 0) ClearPcDevices();
                SetMode(mode);
            }
            OpenSelection(selectionFile, false);
            // OpenSelection replaces the ticks and PickForPcs adds to them, so the PC lists go second.
            if (pcFiles != null) { if (_pendingSel != null) _pendingPcs = pcFiles; else PickForPcs(pcFiles); }
            Log("다시 만들기: 체크를 살펴본 뒤 '팩 만들기...'를 누르면 " + Path.GetFileName(pack) + "로 저장을 권합니다.");
        }

        // driverpack_creator.exe's install window: the open one, or a new one on this window's source.
        internal void OpenInstall()
        {
            var f = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            if (f == null) { f = new MainForm(Src()); f.Show(this); }
            f.Activate();
        }
        readonly ContextMenuStrip _selMenu = new ContextMenuStrip();
        readonly ToolStripMenuItem _savedMenu = new ToolStripMenuItem("저장한 목록 열기");
        string _pendingSel;   // driver list to tick once the driver list is read
        readonly HashSet<string> _pcPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // INFs picked for _pcs
        PickMode _pcMode;     // the mode they were picked with (the last pick's)
        readonly ToolStripDropDown _filterDrop = new ToolStripDropDown { Padding = Padding.Empty };
        readonly TextBox _search = new TextBox();
        PickMode _mode = PickMode.Best;

        readonly ListBox _nav;
        readonly CheckBox _hideAbsent = new CheckBox { Text = "PC에 없는 장치 종류 숨기기", AutoSize = true, Enabled = false };
        bool _navFilling;
        string _navClass;   // null = every class

        readonly Button _showDevices = new Button(), _showInfs = new Button();
        readonly Label _title = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 16, 3) };
        readonly Label _status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted, Margin = new Padding(3, 8, 16, 3) };
        readonly Button _listBtn = new Button { Text = "보기 ▾" };   // fold and tick the shown lines (INF view)
        readonly ContextMenuStrip _listMenu = new ContextMenuStrip();
        readonly ListView _list = new ListView();
        readonly ListView _devices = new ListView();
        // The selected PC device's candidate INFs as cards on the right (UI 시안 B); a click shows why, 이 후보로 바꾸기 takes it.
        readonly Label _candCaption = new Label { AutoSize = true, Margin = new Padding(3, 2, 3, 6) };
        readonly FlowLayoutPanel _candCards = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Margin = new Padding(0), Height = 0 };
        int _candAt = -1;   // the card clicked (a candidate index of the selected device)
        readonly TableLayoutPanel _devicePanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
        bool _deviceView, _devicesFilling;

        readonly Label _inName = new Label { AutoSize = true }, _inSub = new Label { AutoSize = true, ForeColor = Dark.Muted },
                       _inWhy = new Label { AutoSize = true }, _inStats = new Label { AutoSize = true },
                       _inPath = new Label { AutoSize = true, Font = new Font("Consolas", 9f) };
        readonly Button _useCand = new Button(), _openFolder = new Button();
        string _openPath;

        readonly DarkCheckedListBox[] _groups = GroupNames.Select(n => new DarkCheckedListBox { CheckOnClick = true, IntegralHeight = false, Dock = DockStyle.Fill }).ToArray();
        readonly Button _clearFilter = new Button(), _make = new Button();
        readonly ComboBox _format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox _split = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Label _summary = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted };
        readonly TextBox _log = new TextBox();

        List<InfSummary> _rows = new List<InfSummary>();
        bool[] _ticked = new bool[0];   // per row; the list is virtual (tens of thousands of INFs)
        int[] _visibleAll = new int[0]; // rows that pass the filters and the search, every class
        int[] _visible = new int[0];    // those of the class picked on the left
        // The list as Device Manager shows it: a header per device class (folds open/closed),
        // then its rows by device name. Entry >= 0 = row, < 0 = header -(h + 1) of _heads.
        int[] _display = new int[0];
        bool _flat;   // one class picked on the left: its rows only, no header line (UI 시안 B)
        List<KeyValuePair<string, int[]>> _heads = new List<KeyValuePair<string, int[]>>();
        readonly HashSet<string> _open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int _anchor = -1;               // line of the last click, where Ctrl+Shift+click's block starts
        Font _bold;
        string _loadedSource;
        bool _filterQueued;
        string[] _pendingPcs;   // device lists to pick from once the driver list is read
        readonly List<PcDevices> _pcs = new List<PcDevices>();
        int _classTotal;   // device classes in the whole source
        List<DeviceInfo> _pcDevices = new List<DeviceInfo>();
        readonly HashSet<string> _pcClasses = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        // The PC lists' distinct devices with their ranked drivers, and how many PCs have each.
        readonly List<DevicePick> _picks = new List<DevicePick>();
        readonly Dictionary<DevicePick, int> _pickPcs = new Dictionary<DevicePick, int>();
        readonly HashSet<DevicePick> _changed = new HashSet<DevicePick>();   // candidate taken by hand

        public PackForm(string initialSource)
        {
            Text = "드라이버팩 만들기";
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(1320 * k), (int)(860 * k));
            MinimumSize = new Size((int)(900 * k), (int)(520 * k));
            StartPosition = FormStartPosition.CenterParent;
            _source = initialSource ?? "";
            _bold = new Font(Font, FontStyle.Bold);
            _nav = Dark.NavList(k);

            // Top bar: menu buttons for the source, the PC lists, the pick mode and the filters; search.
            Dark.AddMenu(_sourceMenu, "폴더...", () =>
            {
                var picked = Dark.PickFolder(this, "드라이버 폴더 (안의 .zip/.7z/.wim 포함)", DriverService.BrowseStart(_source));
                if (picked != null) { _source = picked; LoadList(); }
            });
            Dark.AddMenu(_sourceMenu, "팩 파일...", () =>
            {
                using (var f = new OpenFileDialog { Title = "드라이버 팩", Filter = "드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim", InitialDirectory = DriverService.BrowseStart(_source) })
                    if (f.ShowDialog(this) == DialogResult.OK) { _source = f.FileName; LoadList(); }
            });
            Dark.AddMenu(_sourceMenu, "다시 읽기", LoadList);
            Dark.AddMenu(_pcMenu, "PC 목록 폴더로 고르기...", () => { var d = PickFolder("PC 장치 목록(*" + DriverService.DeviceListExt + ") 폴더"); if (d != null) PickForPcs(DriverService.DeviceListFiles(d).ToArray()); });
            Dark.AddMenu(_pcMenu, "PC 목록 파일로 고르기...", () => PickForPcs(null));
            Dark.AddMenu(_pcMenu, "목록 병합...", MergeLists);
            _pcMenu.Items.Add(new ToolStripSeparator());
            _clearPcs = Dark.AddMenu(_pcMenu, "PC 장치 지우기", ClearPcDevices);
            _clearPcs.Enabled = false;
            // Pick mode: three segments side by side, the picked one highlighted (full names in the tooltips).
            // the group's 1 px padding in the border color is the outline around the segments
            var modes = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Left, Margin = new Padding(3), Padding = new Padding(1), BackColor = Dark.Border };
            for (int m = 0; m < ModeNames.Length; m++)
            {
                int mode = m;
                Setup(_modeBtns[m], ModeShort[m], () => SetMode((PickMode)mode));
                _modeBtns[m].Margin = new Padding(0);
                _modeBtns[m].AccessibleName = "고르는 방식: " + ModeNames[m];
                _tips.SetToolTip(_modeBtns[m], "고르는 방식: " + ModeNames[m]);
                modes.Controls.Add(_modeBtns[m]);
            }
            Dark.MenuButton(_sourceBtn, _sourceMenu);
            Dark.MenuButton(_pcBtn, _pcMenu);
            Dark.AddMenu(_selMenu, "체크한 INF를 목록으로 저장...", SaveSelection);
            _selMenu.Items.Add(_savedMenu);
            _savedMenu.DropDownItems.Add("(저장한 목록 없음)");   // filled when the menu opens
            _selMenu.Items.Add(new ToolStripSeparator());
            Dark.AddMenu(_selMenu, "파일로 내보내기...", ExportSelection);
            Dark.AddMenu(_selMenu, "파일에서 가져오기...", ImportSelection);
            Dark.AddMenu(_selMenu, "여러 목록 병합...", MergeSelections);
            _selMenu.Opening += delegate { FillSavedMenu(); };
            Dark.MenuButton(_selBtn, _selMenu);
            _filterBtn.AutoSize = true;
            _filterBtn.Click += delegate { _filterDrop.Show(_filterBtn, new Point(0, _filterBtn.Height)); };
            _search.Width = (int)(240 * k);
            _search.Anchor = AnchorStyles.Left;
            _search.AccessibleName = "찾기";
            _search.HandleCreated += delegate { SendMessage(_search.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, "찾기: 장치, INF, 제공자"); };
            _search.TextChanged += delegate { QueueFilter(); };
            var top = Dark.Row(10);
            top.ColumnStyles[4] = new ColumnStyle(SizeType.Percent, 100);
            Setup(_installBtn, "설치 창", OpenInstall);
            _tips.SetToolTip(_installBtn, "이 PC에 드라이버를 설치하는 창을 엽니다.");
            Setup(_themeBtn, "", () => { Dark.Toggle(); DriverService.LightTheme = Dark.Light; SaveTheme(); UpdateThemeButton(); });
            _themeBtn.Font = new Font("Segoe UI Symbol", Font.Size + 1);
            UpdateThemeButton();
            Dark.AddMenu(_toolsMenu, "내 팩 관리...", () => new MyPacksForm(this).Show(this));
            _toolsMenu.Items.Add(new ToolStripSeparator());
            Dark.AddMenu(_toolsMenu, "색인 만들기...", BuildIndex);
            Dark.AddMenu(_toolsMenu, "SDIO 색인 위치...", EditSdioIndexPlace);
            _toolsMenu.Items.Add(new ToolStripSeparator());
            Dark.AddMenu(_toolsMenu, "드라이버팩 병합...", MergePacks);
            Dark.AddMenu(_toolsMenu, "드라이버 폴더 병합...", MergeFolders);
            Dark.AddMenu(_toolsMenu, "이 PC 장치 목록 저장...", SaveDeviceList);
            Dark.AddMenu(_toolsMenu, "저장한 장치 목록 관리...", () => new ListsForm(() => { Activate(); return this; }).Show(this));
            Dark.MenuButton(_toolsBtn, _toolsMenu);
            top.Controls.Add(new Label { Text = "드라이버팩", AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold), Margin = new Padding(3, 3, 12, 3) }, 0, 0);
            top.Controls.Add(_sourceBtn, 1, 0);
            top.Controls.Add(_pcBtn, 2, 0);
            top.Controls.Add(modes, 3, 0);
            top.Controls.Add(_search, 5, 0);
            top.Controls.Add(_selBtn, 6, 0);
            top.Controls.Add(_toolsBtn, 7, 0);
            top.Controls.Add(_installBtn, 8, 0);
            top.Controls.Add(_themeBtn, 9, 0);

            // Filter drop-down: values checked in one list are OR'ed, lists are AND'ed (10/11 + x64 =
            // drivers for both); the counts follow the other lists' filters.
            for (int g = 0; g < GroupNames.Length; g++) _groups[g].ItemCheck += delegate { QueueFilter(); };   // fires before the check changes
            Setup(_clearFilter, "조건 지우기", () =>
            {
                foreach (var lb in _groups)
                    foreach (int j in lb.CheckedIndices.Cast<int>().ToList()) lb.SetItemChecked(j, false);
            });
            var filters = new TableLayoutPanel { ColumnCount = GroupNames.Length, RowCount = 3, Size = new Size((int)(660 * k), (int)(320 * k)), Padding = new Padding((int)(8 * k)), BackColor = Dark.Panel };
            for (int g = 0; g < GroupNames.Length; g++)
            {
                filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / GroupNames.Length));
                filters.Controls.Add(Dark.Caption(GroupNames[g]), g, 0);
                filters.Controls.Add(_groups[g], g, 1);
            }
            filters.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            filters.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            filters.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            filters.Controls.Add(_clearFilter, 0, 2);
            _filterDrop.Items.Add(new ToolStripControlHost(filters) { AutoSize = false, Size = filters.Size, Margin = Padding.Empty, Padding = Padding.Empty });

            // Left: device classes. PC device view: found / devices; INF view: ticked / INFs.
            _nav.SelectedIndexChanged += delegate
            {
                if (_navFilling) return;
                var item = _nav.SelectedItem as NavItem;
                _navClass = item == null ? null : item.Key;
                if (_deviceView) FillDevices(); else ApplyFilter();
            };
            _hideAbsent.CheckedChanged += delegate { ApplyFilter(); };
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(8 * k)) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(Dark.Caption("장치 종류"), 0, 0);
            left.Controls.Add(_nav, 0, 1);
            left.Controls.Add(_hideAbsent, 0, 2);

            // Center: view switch, the class's title and counts, then the PC devices or every INF.
            Setup(_showDevices, "PC 장치", () => SetView(true));
            Setup(_showInfs, "모든 INF", () => SetView(false));
            _showDevices.Enabled = false;
            Dark.AddMenu(_listMenu, "모두 펼치기", () => { _open.UnionWith(_heads.Select(h => h.Key)); BuildDisplay(); });
            Dark.AddMenu(_listMenu, "모두 접기", () => { _open.Clear(); BuildDisplay(); });
            _listMenu.Items.Add(new ToolStripSeparator());
            Dark.AddMenu(_listMenu, "보이는 것 모두 선택", () => SetVisible(true));
            Dark.AddMenu(_listMenu, "보이는 것 모두 해제", () => SetVisible(false));
            Dark.MenuButton(_listBtn, _listMenu);
            _title.Font = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0), Padding = new Padding(4) };
            bar.Controls.AddRange(new Control[] { _showDevices, _showInfs, _title, _chips, _filterBtn, _listBtn, _status });
            _showDevices.Margin = new Padding(3, 3, 0, 3);
            _showInfs.Margin = new Padding(0, 3, 12, 3);

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            // Virtual list with its own check images: setting Checked on 50k real items hangs the window.
            _list.VirtualMode = true;
            _list.StateImageList = Dark.CheckImages((int)(16 * k));
            _list.SmallImageList = new ImageList { ImageSize = new Size(1, (int)(26 * k)) };   // roomier rows
            Dark.DrawHeader(_list);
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
                    (_flat ? "" : "      ") + r.Device, FileName(r.Record.Path),   // the pack and folder: 팩 안 경로 on the right
                    r.Provider, r.DriverVer, string.Join(", ", r.Os), string.Join(", ", r.Arch),
                }) { StateImageIndex = _ticked[entry] ? 1 : 0 };
            };
            // Box = tick (a header ticks its whole class); a header's text folds it open/closed.
            _list.MouseClick += (s, e) =>
            {
                if (UseWaitCursor) return;   // busy: the list stays enabled (a disabled ListView paints light)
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
                if (sel.Length == 0 || UseWaitCursor) return;
                if (e.KeyCode == Keys.Space) Toggle(RowsOf(sel));
                else if ((e.KeyCode == Keys.Right || e.KeyCode == Keys.Left || e.KeyCode == Keys.Enter) && _display[sel[0]] < 0)
                    Fold(sel[0], e.KeyCode == Keys.Enter ? (bool?)null : e.KeyCode == Keys.Right);
                else return;
                e.Handled = true;
            };
            _list.SelectedIndexChanged += delegate
            {
                if (_list.SelectedIndices.Count != 1) return;
                int at = _list.SelectedIndices[0];
                if (at < _display.Length && _display[at] >= 0) ShowInspector(null, -1, _display[at]);
            };
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            Dark.HeaderCheck(_list, () => { int n = _visible.Count(i => _ticked[i]); return n == 0 ? 0 : n == _visible.Length ? 1 : 2; });
            _list.ColumnClick += (s, e) =>
            {
                if (e.Column != 0 || UseWaitCursor || _visible.Length == 0) return;
                SetVisible(_visible.Any(i => !_ticked[i]));   // all ticked: untick; else tick all
            };
            _list.Columns.Add("장치 종류 / 장치", (int)(280 * k));
            _list.Columns.Add("INF", (int)(280 * k));
            _list.Columns.Add("제공자", (int)(130 * k));
            _list.Columns.Add("날짜, 버전", (int)(150 * k));
            _list.Columns.Add("OS", (int)(100 * k));
            _list.Columns.Add("아키텍처", (int)(90 * k));

            // PC device view: each distinct device with the INF picked for it, and its candidates.
            _devices.Dock = DockStyle.Fill;
            _devices.View = View.Details;
            _devices.FullRowSelect = true;
            _devices.HideSelection = false;
            _devices.MultiSelect = false;
            _devices.CheckBoxes = true;
            _devices.SmallImageList = new ImageList { ImageSize = new Size(1, (int)(26 * k)) };
            _devices.Columns.Add("장치", (int)(300 * k));
            _devices.Columns.Add("고른 INF", (int)(220 * k));
            _devices.Columns.Add("후보", (int)(60 * k));
            _devices.Columns.Add("PC", (int)(60 * k));
            Dark.DrawHeader(_devices);
            _devices.ItemChecked += (s, e) =>
            {
                if (_devicesFilling) return;
                var p = (DevicePick)e.Item.Tag;
                if (p.Chosen < 0) { if (e.Item.Checked) e.Item.Checked = false; return; }   // nothing to tick
                _ticked[p.Candidates[p.Chosen].Row] = e.Item.Checked;
                SyncDeviceChecks();
                _list.Invalidate();
                UpdateStatus();
            };
            _devices.SelectedIndexChanged += delegate
            {
                var p = SelectedPick();
                FillCandidates(p);
                ShowInspector(p, p == null ? -1 : p.Chosen);
            };
            _devicePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _devicePanel.Controls.Add(_devices, 0, 0);

            var views = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            views.Controls.Add(_list);
            views.Controls.Add(_devicePanel);
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding((int)(6 * k), 0, (int)(6 * k), (int)(6 * k)) };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            center.Controls.Add(bar, 0, 0);
            center.Controls.Add(views, 0, 1);

            // Right: the selected INF (what, why, where), then the log.
            Setup(_useCand, "이 후보로 바꾸기", UseSelectedCandidate);
            Setup(_openFolder, "폴더 열기", () => { if (_openPath != null) Process.Start("explorer.exe", "/select,\"" + _openPath + "\""); });
            _useCand.Enabled = _openFolder.Enabled = false;
            _inName.Font = new Font("Consolas", Font.Size + 2, FontStyle.Bold);
            int wide = (int)(300 * k);
            foreach (var l in new[] { _inName, _inSub, _inWhy, _inStats, _inPath }) { l.MaximumSize = new Size(wide, 0); l.Margin = new Padding(3, 2, 3, 6); }
            _candCaption.AutoSize = false;   // height set with its text: 0 in the INF view
            _candCaption.Width = wide;
            _candCaption.Font = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold);
            _candCards.Width = wide + (int)(10 * k);   // room for the scroll bar
            // Docked along the panel's bottom (UI 시안 B): always in view, in both views and with the log open.
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Bottom, Margin = new Padding(0), WrapContents = true, Padding = new Padding((int)(8 * k)) };
            actions.Controls.AddRange(new Control[] { _useCand, _openFolder });
            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.WordWrap = false;
            _log.Font = new Font("Consolas", Font.Size);
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(10 * k)), AutoScroll = true };
            foreach (var c in new Control[] { _candCaption, _candCards, Dark.Caption("고른 INF"), _inName, _inSub, Dark.Caption("왜 이것인가"), _inWhy, _inStats, Dark.Caption("팩 안 경로"), _inPath })
            {
                right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                right.Controls.Add(c, 0, right.RowStyles.Count - 1);
            }
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            // Closed = its row 0 px high, not hidden: a control hidden on the form and shown later loses its window.
            Setup(_logBtn, "로그 ▸", () =>
            {
                var rows = ((TableLayoutPanel)_log.Parent).RowStyles;
                bool open = rows[2].Height == 0;
                rows[2] = new RowStyle(SizeType.Absolute, open ? 150 * k : 0);
                _logBtn.Text = open ? "로그 ▾" : "로그 ▸";
                if (open) { _log.SelectionStart = _log.TextLength; _log.ScrollToCaret(); }
            });

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250 * k));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330 * k));
            body.Controls.Add(left, 0, 0);
            body.Controls.Add(center, 1, 0);
            var rightPanel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            rightPanel.Controls.Add(right);
            rightPanel.Controls.Add(actions);
            right.BringToFront();   // the fill is laid out after the bottom bar
            body.Controls.Add(rightPanel, 2, 0);
            left.BackColor = rightPanel.BackColor = Dark.Panel;

            // Bottom bar: the PC summary, then how to write the pack.
            // .7z first: zip compresses each file alone, so a pack of many similar driver versions
            // comes out several times larger than the solid 7z it came from (SDIO: 393 MB -> 4.3 GB).
            _format.Items.AddRange(new object[] { ".7z (작게, 권장)", ".zip (호환 좋음, 비슷한 드라이버가 많으면 몇 배 커짐)", ".wim (압축 안 함)" });
            _format.SelectedIndex = 0;
            _format.DropDownWidth = (int)(330 * k);
            _format.Width = (int)(150 * k);
            _split.Items.AddRange(SplitNames);
            _split.SelectedIndex = 0;
            _split.Width = (int)(170 * k);
            Setup(_make, "팩 만들기...", Make);
            _make.Tag = Dark.AccentTag;
            _make.MinimumSize = new Size((int)(120 * k), 0);
            var bottom = Dark.Row(6);
            bottom.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100);
            bottom.Controls.Add(_summary, 0, 0);
            bottom.Controls.Add(_logBtn, 1, 0);
            bottom.Controls.Add(_format, 3, 0);
            bottom.Controls.Add(_split, 4, 0);
            bottom.Controls.Add(_make, 5, 0);

            _log.Margin = new Padding(0);
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new Padding(0) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));   // the log: 150 px when open
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(top, 0, 0);
            root.Controls.Add(body, 0, 1);
            root.Controls.Add(_log, 0, 2);
            root.Controls.Add(bottom, 0, 3);
            top.BackColor = bottom.BackColor = Dark.Panel;
            top.Padding = bottom.Padding = new Padding((int)(8 * k));
            Controls.Add(root);
            Dark.Apply(this);
            foreach (ToolStrip strip in new ToolStrip[] { _sourceMenu, _pcMenu, _selMenu, _filterDrop, _toolsMenu, _listMenu }) Dark.Apply(strip);
            Dark.Apply(filters);
            // Not again when a driver list or PC lists already started a load (it would clear their ticks).
            Shown += delegate { if (_loadedSource == null && !UseWaitCursor && DriverService.SourceExists(Src())) LoadList(); };
            SetMode(PickMode.Best);
            UpdateSource();
            UpdatePcSummary();
            SetView(false);
            ShowInspector(null, -1);
        }

        static void Setup(Button b, string text, Action onClick)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Click += delegate { onClick(); };
        }

        string Src() { return _source.Trim().Trim('"'); }

        void UpdateSource()
        {
            string src = Src();
            string name = src.Length == 0 ? "없음" : Path.GetFileName(src.TrimEnd('\\'));
            _sourceBtn.Text = "소스: " + (name.Length > 0 ? name : src) + " ▾";
        }

        void SetMode(PickMode mode)
        {
            _mode = mode;
            for (int m = 0; m < ModeNames.Length; m++)
            {
                bool on = m == (int)mode;
                _modeBtns[m].BackColor = _modeBtns[m].FlatAppearance.BorderColor = on ? Dark.Selected : Dark.Field;
                _modeBtns[m].Font = on ? _bold : Font;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, string l);

        // The sun switches to light, the moon to dark.
        void UpdateThemeButton()
        {
            _themeBtn.Text = Dark.Light ? "\u263E" : "\u2600";
            _themeBtn.AccessibleName = Dark.Light ? "다크 모드로 바꾸기" : "라이트 모드로 바꾸기";
            _tips.SetToolTip(_themeBtn, _themeBtn.AccessibleName);
        }

        void SaveTheme()
        {
            try { DriverService.SaveSettings(DriverService.SettingsFile); }
            catch (Exception ex) { Log("테마를 저장하지 못했습니다(이번 실행에만 적용): " + ex.Message); }
        }

        // One chip per filter value checked in the 조건 drop-down; clicking a chip unchecks it.
        void UpdateChips()
        {
            var on = new List<KeyValuePair<int, int>>();
            for (int g = 0; g < _groups.Length; g++)
                foreach (int j in _groups[g].CheckedIndices) on.Add(new KeyValuePair<int, int>(g, j));
            string key = string.Join(",", on.Select(x => x.Key + ":" + x.Value));
            if (key == _chipKey) return;
            _chipKey = key;
            _chips.SuspendLayout();
            foreach (Control c in _chips.Controls.Cast<Control>().ToList()) c.Dispose();
            foreach (var x in on)
            {
                int g = x.Key, j = x.Value;
                string value = ((GroupItem)_groups[g].Items[j]).Value;
                var chip = new Button { Text = value + "  ×", AutoSize = true, Margin = new Padding(0, 3, 6, 3), AccessibleName = GroupNames[g] + " " + value + " 조건 지우기" };
                chip.Click += delegate { _groups[g].SetItemChecked(j, false); BeginInvoke((Action)UpdateChips); };   // later: not while its own click runs
                Dark.Apply(chip);
                chip.BackColor = chip.FlatAppearance.BorderColor = Dark.Selected;
                chip.ForeColor = Dark.Info;
                _chips.Controls.Add(chip);
            }
            _chips.ResumeLayout();
        }

        // PC device view (needs PC lists) or every INF; the class list follows.
        void SetView(bool devices)
        {
            _deviceView = devices && _picks.Count > 0;
            // Both views stay visible, the shown one on top: a panel hidden when the form was made and
            // shown later lost its window (and its list's items) under the PC device view.
            if (_deviceView) _devicePanel.BringToFront(); else _list.BringToFront();
            _listBtn.Visible = !_deviceView;
            if (!_deviceView) FillCandidates(null);   // the cards belong to the PC device view
            _showDevices.BackColor = _deviceView ? Dark.Selected : Dark.Field;
            _showInfs.BackColor = _deviceView ? Dark.Field : Dark.Selected;
            _showDevices.Font = _deviceView ? _bold : Font;
            _showInfs.Font = _deviceView ? Font : _bold;
            _navClass = null;
            RefreshNav();
            if (_deviceView) FillDevices(); else ApplyFilter();
        }

        async void LoadList()
        {
            string src = Src();
            UpdateSource();
            if (!DriverService.SourceExists(src))
            {
                Dark.Message(this, "드라이버 폴더나 팩 파일(.zip/.7z/.wim)을 고르세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetBusy(true, "INF 목록 읽는 중...");
            try
            {
                var errors = new List<string>();
                var rows = await Task.Run(() => DriverService.ListRecords(src, errors).Select(DriverService.Summarize)
                                                .OrderBy(s => s.Record.Path, StringComparer.OrdinalIgnoreCase).ToList());
                foreach (var e in errors) Log("건너뜀(읽을 수 없는 팩): " + e);
                _visible = _visibleAll = new int[0];
                BuildDisplay();   // empty the list before its rows change under it
                _rows = rows;
                _loadedSource = src;
                DriverService.RememberSource(src);
                _ticked = new bool[rows.Count];
                // Old picks point at rows of the old list.
                _picks.Clear();
                _pickPcs.Clear();
                _changed.Clear();
                _pcPaths.Clear();
                _classTotal = rows.Select(r => r.Class).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                _showInfs.Text = string.Format("모든 INF ({0:N0})", rows.Count);
                for (int g = 0; g < _groups.Length; g++)
                {
                    _groups[g].Items.Clear();
                    _groups[g].Items.AddRange(rows.SelectMany(r => GroupKeys[g](r).Distinct(StringComparer.OrdinalIgnoreCase)).GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => g == 0 ? DriverService.OsOrder(x.Key) : 0).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(x => (object)new GroupItem { Value = x.Key, Count = x.Count() }).ToArray());
                }
                UpdatePcSummary();
                SetView(false);
                Log(string.Format("{0}: INF {1}개", src, rows.Count));
                SetBusy(false, "");
                if (_pendingSel != null) { var f = _pendingSel; _pendingSel = null; OpenSelection(f, true); }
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
            if (_rows.Count == 0) { Dark.Message(this, "먼저 드라이버 목록을 읽으세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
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
            var mode = _mode;
            var records = _rows.Select(r => r.Record).ToList();
            SetBusy(true, "PC 장치에 맞는 드라이버 찾는 중...");
            try
            {
                var lines = new List<string>();
                var report = new List<DevicePick>();
                var pcs = await Task.Run(() => DriverService.LoadDeviceLists(files, lines.Add));
                var picked = await Task.Run(() => DriverService.PickForPcs(records, pcs, mode, lines.Add, report));
                foreach (var l in lines) Log(l);
                int added = picked.Count(i => !_ticked[i]);
                foreach (int i in picked) { _ticked[i] = true; _pcPaths.Add(_rows[i].Record.Path); }
                _pcMode = mode;
                _pcs.AddRange(pcs);
                foreach (var r in report) { var key = PickKey(r); _picks.RemoveAll(x => PickKey(x) == key); _picks.Add(r); }
                CountPickPcs();
                _pcDevices = DriverService.DistinctDevices(_pcDevices.Concat(pcs.SelectMany(p => p.Devices)));
                bool guessed;
                _pcClasses.UnionWith(_pcDevices.Select(d => DriverService.DeviceClass(d, out guessed)));
                _pcClasses.Remove(DriverService.OtherDevicesClass);   // unknown class: shows no drivers of its own
                _hideAbsent.Enabled = _clearPcs.Enabled = true;
                UpdatePcSummary();
                SetView(true);
                Log(string.Format("목록 {0}개 ({1}): INF {2}개 선택, 그중 새로 {3}개", pcs.Count, ModeNames[(int)mode], picked.Count, added));
            }
            catch (Exception ex)
            {
                Log("PC 목록으로 고르지 못했습니다: " + ex.Message);
            }
            SetBusy(false, "");
        }

        // One row per device as the log counts them (Windows + hardware IDs): the same device with
        // another driver version on some PCs is matched apart but shown once.
        static string PickKey(DevicePick p)
        {
            return p.Os + "|" + string.Join(";", p.Device.HardwareIds);
        }

        // How many PCs (by name) have each picked device on that Windows.
        void CountPickPcs()
        {
            _pickPcs.Clear();
            var byOs = _pcs.GroupBy(p => p.Os.ToString()).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var pick in _picks)
            {
                string ids = string.Join(";", pick.Device.HardwareIds);
                List<PcDevices> same;
                _pickPcs[pick] = !byOs.TryGetValue(pick.Os.ToString(), out same) ? 0
                    : same.Where(pc => pc.Devices.Any(d => string.Join(";", d.HardwareIds) == ids))
                          .SelectMany(DriverService.ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            }
        }

        // Forget the PC lists' devices (the ticks they made stay).
        void ClearPcDevices()
        {
            _pcDevices = new List<DeviceInfo>();
            _pcs.Clear();
            _picks.Clear();
            _pickPcs.Clear();
            _changed.Clear();
            _pcPaths.Clear();
            _pcClasses.Clear();
            UpdatePcSummary();
            _hideAbsent.Enabled = _clearPcs.Enabled = false;
            if (_hideAbsent.Checked) _hideAbsent.Checked = false;   // refilters
            SetView(false);
            Log("PC 장치 목록을 지웠습니다 (체크한 드라이버는 그대로).");
        }

        // From the device list window: pick now, or once the driver list is read.
        public void PickWhenLoaded(string[] files)
        {
            if (_rows.Count > 0) { PickForPcs(files); return; }
            _pendingPcs = files;
            Log(string.Format("드라이버 목록을 읽으면 PC 장치 목록 {0}개로 고릅니다.", files.Length));
            if (DriverService.SourceExists(Src())) LoadList();
        }

        string PickFolder(string description)
        {
            var picked = Dark.PickFolder(this, description, DriverService.LastListFolder);
            if (picked != null) DriverService.RememberListFolder(picked);
            return picked;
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
            BeginInvoke((Action)(() => { _filterQueued = false; if (_deviceView) FillDevices(); else ApplyFilter(); }));
        }

        bool Found(string text, string query)
        {
            return text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Show the rows that pass every filter list and the search; recount each list's values
        // over the rows that pass the other lists (what checking that value would show).
        void ApplyFilter()
        {
            var keys = _groups.Select(lb => new HashSet<string>(lb.CheckedItems.Cast<GroupItem>().Select(x => x.Value), StringComparer.OrdinalIgnoreCase)).ToArray();
            var counts = _groups.Select(lb => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)).ToArray();
            var visible = new List<int>();
            string q = _search.Text.Trim();
            // Ticked drivers' classes stay: an APO or filter INF is picked for a device of another class.
            HashSet<string> shown = null;
            if (_hideAbsent.Checked && _pcClasses.Count > 0)
            {
                shown = new HashSet<string>(_pcClasses, _pcClasses.Comparer);
                for (int i = 0; i < _rows.Count; i++) if (_ticked[i]) shown.Add(_rows[i].Class);
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (shown != null && !shown.Contains(r.Class)) continue;
                if (q.Length > 0 && !Found(r.Device, q) && !Found(r.Record.Path, q) && !Found(r.Provider, q)) continue;
                var values = GroupKeys.Select(f => f(r)).ToArray();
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
            int on = keys.Sum(x => x.Count);
            _filterBtn.Text = on > 0 ? string.Format("+ 조건 ({0})", on) : "+ 조건";
            UpdateChips();
            _visibleAll = visible.ToArray();
            // The class list picks INF classes only in the INF view (in the PC view it picks device classes).
            string cls = _deviceView ? null : _navClass;
            if (cls != null && !_visibleAll.Any(i => string.Equals(_rows[i].Class, cls, StringComparison.OrdinalIgnoreCase))) _navClass = cls = null;
            _visible = cls == null ? _visibleAll : _visibleAll.Where(i => string.Equals(_rows[i].Class, cls, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (cls != null) _open.Add(cls);   // one class picked: show its INFs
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
            bool flat = !_deviceView && _navClass != null && heads.Count == 1;
            for (int h = 0; h < heads.Count; h++)
            {
                if (flat) { display.AddRange(heads[h].Value); continue; }
                display.Add(-(h + 1));
                if (_open.Contains(heads[h].Key)) display.AddRange(heads[h].Value);
            }
            _flat = flat;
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

        string PickClass(DevicePick p)
        {
            bool guessed;
            return DriverService.DeviceClass(p.Device, out guessed);
        }

        // The class list for the current view, keeping the class picked when it is still there.
        void RefreshNav()
        {
            var items = new List<NavItem>();
            if (_deviceView)
            {
                Func<IEnumerable<DevicePick>, NavItem> item = ps =>
                {
                    var l = ps.ToList();
                    int found = l.Count(p => p.Chosen >= 0);
                    return new NavItem { Count = found + "/" + l.Count, Warn = found < l.Count };
                };
                var all = item(_picks);
                all.Text = "전체";
                items.Add(all);
                foreach (var g in _picks.GroupBy(PickClass, StringComparer.CurrentCultureIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
                {
                    var it = item(g);
                    it.Key = it.Text = g.Key;
                    items.Add(it);
                }
            }
            else
            {
                items.Add(new NavItem { Text = "전체", Count = _visibleAll.Count(i => _ticked[i]) + "/" + _visibleAll.Length.ToString("N0") });
                foreach (var g in _visibleAll.GroupBy(i => _rows[i].Class, StringComparer.OrdinalIgnoreCase)
                                             .OrderBy(g => !g.Any(i => _rows[i].HasDevices)).ThenBy(g => !_rows[g.First()].ClassKnown)
                                             .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
                    items.Add(new NavItem { Key = g.Key, Text = g.Key, Count = g.Count(i => _ticked[i]) + "/" + g.Count() });
            }
            var old = _nav.Items.Cast<NavItem>().ToList();
            if (old.Count == items.Count && old.Select(x => x.Key).SequenceEqual(items.Select(x => x.Key)))
            {
                for (int i = 0; i < old.Count; i++) { old[i].Count = items[i].Count; old[i].Warn = items[i].Warn; }
                _nav.Invalidate();
                return;
            }
            _navFilling = true;
            _nav.BeginUpdate();
            _nav.Items.Clear();
            _nav.Items.AddRange(items.ToArray());
            int at = items.FindIndex(x => string.Equals(x.Key, _navClass, StringComparison.OrdinalIgnoreCase));
            _nav.SelectedIndex = at >= 0 ? at : 0;
            _nav.EndUpdate();
            _navFilling = false;
        }

        // The PC devices of the class picked (and the search), missing drivers last.
        void FillDevices()
        {
            string q = _search.Text.Trim();
            var keep = SelectedPick();
            _devicesFilling = true;
            _devices.BeginUpdate();
            _devices.Items.Clear();
            foreach (var p in _picks.Where(p => _navClass == null || string.Equals(PickClass(p), _navClass, StringComparison.CurrentCultureIgnoreCase))
                                    .Where(p => q.Length == 0 || Found(p.Device.Name, q) || p.Device.HardwareIds.Any(id => Found(id, q))
                                                || (p.Chosen >= 0 && Found(_rows[p.Candidates[p.Chosen].Row].Record.Path, q)))
                                    .OrderBy(p => p.Chosen < 0).ThenBy(p => p.Device.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                int pcs;
                _pickPcs.TryGetValue(p, out pcs);
                var item = new ListViewItem(new[]
                {
                    p.Device.Name ?? p.Device.HardwareIds.FirstOrDefault(),
                    p.Chosen >= 0 ? FileName(_rows[p.Candidates[p.Chosen].Row].Record.Path) : "드라이버 없음",
                    p.Candidates.Count + "개", pcs + "대",
                }) { Tag = p, Checked = p.Chosen >= 0 && _ticked[p.Candidates[p.Chosen].Row] };
                if (p.Chosen < 0) item.ForeColor = Dark.Bad;
                _devices.Items.Add(item);
                if (p == keep) item.Selected = true;
            }
            _devices.EndUpdate();
            _devicesFilling = false;
            if (_devices.SelectedItems.Count == 0) { FillCandidates(null); ShowInspector(null, -1); }
            UpdateStatus();
        }

        // After a tick changed: every device whose INF it is shows it.
        void SyncDeviceChecks()
        {
            _devicesFilling = true;
            foreach (ListViewItem item in _devices.Items)
            {
                var p = (DevicePick)item.Tag;
                bool on = p.Chosen >= 0 && _ticked[p.Candidates[p.Chosen].Row];
                if (item.Checked != on) item.Checked = on;
            }
            _devicesFilling = false;
        }

        DevicePick SelectedPick()
        {
            return _devices.SelectedItems.Count == 1 ? (DevicePick)_devices.SelectedItems[0].Tag : null;
        }

        // One card per candidate, best first: version and date, then the INF, how it matched and whether
        // it is signed for this Windows. select: the card to highlight (-1: the chosen one).
        void FillCandidates(DevicePick p, int select = -1)
        {
            float k = DeviceDpi / 96f;
            _candCards.SuspendLayout();
            foreach (Control c in _candCards.Controls.Cast<Control>().ToList()) c.Dispose();
            _candAt = p == null ? -1 : select >= 0 ? select : p.Chosen;
            // Never hidden: a control hidden on the form and shown later loses its window (its text stays blank).
            if (p == null) _candCaption.Text = _deviceView ? "PC 장치를 고르면 후보 INF가 여기에 나옵니다." : "";
            else _candCaption.Text = p.Device.Name;
            _candCaption.Height = _candCaption.Text.Length == 0 ? 0 : _candCaption.GetPreferredSize(new Size(_candCaption.Width, 0)).Height;
            if (p != null)
            {
                int height = (int)(50 * k);
                for (int i = 0; i < p.Candidates.Count; i++)
                {
                    var c = p.Candidates[i];
                    int at = i;
                    string top = string.Format("{0}{1}  ·  {2}", i == p.Chosen ? "✓ " : "", c.Inf.Version, c.Inf.Date == DateTime.MinValue ? "날짜 없음" : c.Inf.Date.ToString("yyyy-MM-dd"));
                    string bottom = string.Format("{0}순위 · {1} · {2}{3}", i + 1, FileName(c.Inf.Path), c.ByHardwareId ? "하드웨어 ID" : "호환 ID",
                                                  c.Inf.CatalogOk ? "" : " · 이 Windows용 아님");
                    var card = new Button { Text = "", AccessibleName = (i == p.Chosen ? "고름: " : "후보: ") + top + ", " + bottom, Tag = at,
                                            Size = new Size(_candCards.Width - (int)(24 * k), height), Margin = new Padding(3, 2, 3, 4) };
                    card.Click += delegate { _candAt = at; MarkCards(); ShowInspector(SelectedPick(), at); };
                    card.Paint += (s, e) =>
                    {
                        var box = Rectangle.Inflate(((Control)s).ClientRectangle, -(int)(10 * k), -(int)(6 * k));
                        var flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                        int half = box.Height / 2;
                        using (var bold = new Font(Font, at == p.Chosen ? FontStyle.Bold : FontStyle.Regular))
                            TextRenderer.DrawText(e.Graphics, top, bold, new Rectangle(box.Left, box.Top, box.Width, half), Dark.Text, flags | TextFormatFlags.Top);
                        TextRenderer.DrawText(e.Graphics, bottom, Font, new Rectangle(box.Left, box.Top + half, box.Width, box.Height - half),
                                              c.Inf.CatalogOk ? Dark.Muted : Dark.Bad, flags | TextFormatFlags.Bottom);
                    };
                    Dark.Apply(card);
                    _candCards.Controls.Add(card);
                }
                _candCards.Height = Math.Min(p.Candidates.Count, 5) * (height + (int)(6 * k)) + (int)(4 * k);   // up to five, then it scrolls
            }
            if (p == null) _candCards.Height = 0;
            _candCards.ResumeLayout();
            MarkCards();
        }

        // The clicked card is highlighted (selected color, accent border).
        void MarkCards()
        {
            foreach (Button card in _candCards.Controls)
            {
                bool on = (int)card.Tag == _candAt;
                card.BackColor = on ? Dark.Selected : Dark.Field;
                card.FlatAppearance.BorderColor = on ? Dark.Accent : Dark.Border;
            }
        }

        // Take the candidate selected below for its device: tick it, untick the old one unless
        // another device still uses it.
        void UseSelectedCandidate()
        {
            var p = SelectedPick();
            if (p == null || _candAt < 0 || UseWaitCursor) return;
            int at = _candAt;
            if (at == p.Chosen) return;
            int old = p.Chosen >= 0 ? p.Candidates[p.Chosen].Row : -1;
            p.Chosen = at;
            _changed.Add(p);
            _ticked[p.Candidates[at].Row] = true;
            if (old >= 0 && !_picks.Any(x => x.Chosen >= 0 && x.Candidates[x.Chosen].Row == old)) _ticked[old] = false;
            Log(string.Format("{0}: {1} → {2}", p.Device.Name, old >= 0 ? FileName(_rows[old].Record.Path) : "없음", FileName(p.Candidates[at].Inf.Path)));
            FillDevices();
            _list.Invalidate();
            FillCandidates(p, at);
            ShowInspector(p, at);
        }

        // "sub/DP_LAN.7z|x/y/a.inf" -> "a.inf"
        static string FileName(string path)
        {
            int cut = path.LastIndexOfAny(new[] { '/', '\\', DriverService.PackSep });
            return cut >= 0 ? path.Substring(cut + 1) : path;
        }

        // The right panel: an INF (row), or a device's candidate (why it ranks where it does).
        void ShowInspector(DevicePick p, int cand, int row = -1)
        {
            if (p != null && cand >= 0) row = p.Candidates[cand].Row;
            _useCand.Enabled = p != null && cand >= 0 && cand != p.Chosen && !UseWaitCursor;
            _openPath = null;
            if (row < 0)
            {
                _inName.Text = p != null ? "드라이버 없음" : "—";
                _inSub.Text = p != null ? p.Device.Name : "목록에서 장치나 INF를 고르세요.";
                _inWhy.Text = p != null ? "소스에 이 장치에 맞는 INF가 없습니다.\r\n" + string.Join("\r\n", p.Device.HardwareIds.Take(3)) : "";
                _inStats.Text = _inPath.Text = "";
                _openFolder.Enabled = false;
                return;
            }
            var r = _rows[row];
            _inName.Text = FileName(r.Record.Path);
            _inSub.Text = string.Format("{0} · {1} · {2}", r.Provider, r.Class, r.DriverVer);
            if (p != null)
            {
                var c = p.Candidates[cand];
                var why = new List<string>
                {
                    "• " + (c.ByHardwareId ? "하드웨어 ID가 맞음" : "호환 ID만 맞음") + "\r\n   " + c.MatchedId,
                    string.Format("• 후보 {0}개 중 {1}순위{2}", p.Candidates.Count, cand + 1,
                                  cand != p.Chosen ? "" : _changed.Contains(p) ? " · 고름 (직접 바꿈)" : cand == 0 ? " · 고름" : " · 고름 (설치된 버전과 같음)"),
                    "• " + (c.Inf.CatalogOk ? "카탈로그가 이 Windows용으로 서명됨" : "카탈로그가 이 Windows용이 아님"),
                    "• 대상: " + p.Os,
                };
                _inWhy.Text = string.Join("\r\n", why);
                int pcs;
                _pickPcs.TryGetValue(p, out pcs);
                _inStats.Text = string.Format("이 장치가 있는 PC {0}대", pcs);
            }
            else
            {
                _inWhy.Text = string.Format("• 장치: {0}\r\n• OS: {1}\r\n• 아키텍처: {2}", r.Device, string.Join(", ", r.Os), string.Join(", ", r.Arch));
                int users = _picks.Count(x => x.Chosen >= 0 && x.Candidates[x.Chosen].Row == row);
                _inStats.Text = users > 0 ? string.Format("PC 장치 {0}개가 이 INF를 고름", users) : (_ticked[row] ? "체크됨" : "체크 안 됨");
            }
            _inPath.Text = r.Record.Path;
            // A loose INF of a folder source can be shown in Explorer; one inside a pack file cannot.
            if (r.Record.Path.IndexOf(DriverService.PackSep) < 0 && Directory.Exists(_loadedSource ?? ""))
            {
                var full = Path.Combine(_loadedSource, r.Record.Path.Replace('/', '\\'));
                if (File.Exists(full)) _openPath = full;
            }
            _openFolder.Enabled = _openPath != null;
        }

        // "PC 49대 · 사양 2종" on the PC button; devices found / missing in the bottom bar.
        void UpdatePcSummary()
        {
            if (_pcs.Count == 0)
            {
                _pcBtn.Text = "PC: 없음 ▾";
                _summary.Text = "PC 목록(.drvlist)으로 고르면 장치마다 고른 INF와 이유가 나옵니다.";
                _showDevices.Text = "PC 장치";
                _showDevices.Enabled = false;
                return;
            }
            int pcs = _pcs.SelectMany(DriverService.ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            int models = _pcs.Select(p => p.Profile ?? "?").Distinct().Count();
            int found = _picks.Count(p => p.Chosen >= 0);
            _pcBtn.Text = string.Format("PC: {0}대 · 사양 {1}종 ▾", pcs, models);
            _summary.Text = string.Format("PC {0}대 · 장치 {1} · 찾음 {2} · 없음 {3}", pcs, _picks.Count, found, _picks.Count - found);
            _showDevices.Text = string.Format("PC 장치 ({0})", _picks.Count);
            _showDevices.Enabled = true;
        }

        // A one-row bar of n auto-sized columns.
        List<InfSummary> Ticked()
        {
            return Enumerable.Range(0, _rows.Count).Where(i => _ticked[i]).Select(i => _rows[i]).ToList();
        }

        void UpdateStatus()
        {
            Dark.RefreshHeader(_list);
            // Ticks survive filter changes (combine several filtered picks); say when some are hidden.
            int ticked = _ticked.Count(t => t);
            _title.Text = _navClass ?? "전체";
            if (_deviceView)
                _status.Text = string.Format("장치 {0}   ·   선택 {1} INF", _devices.Items.Count, ticked);
            else
            {
                int shown = _visible.Count(i => _ticked[i]);
                _status.Text = string.Format("종류 {0} / {1}   ·   선택 {2} INF{3}   ·   표시 {4:N0} / {5:N0}", _heads.Count, _classTotal, ticked,
                                             ticked > shown ? string.Format(" (안 보이는 것 {0}개 포함)", ticked - shown) : "", _visible.Length, _rows.Count);
            }
            _make.Text = ticked > 0 ? string.Format("팩 만들기  ·  INF {0}개", ticked) : "팩 만들기...";
            RefreshNav();
        }

        async void Make()
        {
            var picked = Ticked();
            if (picked.Count == 0) { Dark.Message(this, "드라이버를 하나 이상 체크하세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string ext = ((string)_format.SelectedItem).Split(' ')[0], src = _loadedSource;
            int mode = _split.SelectedIndex;
            string file;
            using (var dlg = new SaveFileDialog
            {
                Title = mode == 0 ? "만들 드라이버팩" : "만들 드라이버팩 (이름 뒤에 _<장치 종류/팩 이름>이 붙습니다)",
                Filter = string.Format("드라이버 팩 (*{0})|*{0}", ext), OverwritePrompt = mode == 0,
                FileName = _rebuildTarget != null && mode == 0 ? Path.GetFileNameWithoutExtension(_rebuildTarget) + ext : "drivers" + ext,
                InitialDirectory = _rebuildTarget != null ? Path.GetDirectoryName(_rebuildTarget) : DriverService.MyPackFolder,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            _rebuildTarget = null;
            // Each INF's version, class and device go in the pack's record for 내 팩 관리.
            var info = new Dictionary<string, InfSummary>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in picked) info[s.Record.Path] = s;
            // The PC lists go in the pack too, so 다시 만들기 picks for them again.
            var pcs = _pcs.Count == 0 ? null : new PackPcs { Pcs = _pcs.ToList(), Mode = _pcMode, Paths = new HashSet<string>(_pcPaths, StringComparer.OrdinalIgnoreCase) };
            // Output file -> INF paths.
            var jobs = mode == 0 ? new Dictionary<string, List<string>> { { file, picked.Select(s => s.Record.Path).ToList() } }
                : picked.GroupBy(s => mode == 1 ? s.Class : SourcePack(s.Record.Path), StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "_" + SafeName(g.Key) + ext),
                                      g => g.Select(s => s.Record.Path).ToList(), StringComparer.OrdinalIgnoreCase);
            if (mode != 0)
            {
                var existing = jobs.Keys.Where(File.Exists).ToList();
                if (existing.Count > 0 && Dark.Message(this, string.Format("이미 있는 파일 {0}개를 덮어씁니다:\n{1}", existing.Count,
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
                    await Task.Run(() => DriverService.BuildDriverPack(src, job.Value, job.Key, line => BeginInvoke((Action)(() => Log("  " + line))), info, pcs));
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

        // ---- driver lists: the ticked INFs saved by name (selections folder), or exported/imported anywhere ----

        List<string> TickedPaths() { return Ticked().Select(r => r.Record.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        bool NothingTicked(List<string> paths)
        {
            if (paths.Count > 0) return false;
            Dark.Message(this, "체크한 드라이버가 없습니다. 목록에 넣을 INF를 먼저 체크하세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }

        void SaveSelection()
        {
            var paths = TickedPaths();
            if (NothingTicked(paths)) return;
            var name = Dark.Ask(this, "드라이버 목록 저장", string.Format("체크한 INF {0}개를 저장할 이름:", paths.Count), "");
            if (name == null) return;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                Dark.Message(this, "이름에 쓸 수 없는 글자가 있습니다: " + name, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var file = Path.Combine(DriverService.SelectionFolder, name + DriverService.SelectionExt);
            if (File.Exists(file) && Dark.Message(this, string.Format("'{0}' 목록이 이미 있습니다. 바꿀까요?", name), Text,
                                                  MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            WriteSelection(file, paths);
        }

        void ExportSelection()
        {
            var paths = TickedPaths();
            if (NothingTicked(paths)) return;
            using (var dlg = new SaveFileDialog { Title = "드라이버 목록 내보내기", FileName = "드라이버 목록" + DriverService.SelectionExt,
                                                 Filter = string.Format("드라이버 목록 (*{0})|*{0}", DriverService.SelectionExt) })
                if (dlg.ShowDialog(this) == DialogResult.OK) WriteSelection(dlg.FileName, paths);
        }

        void WriteSelection(string file, List<string> paths)
        {
            try
            {
                DriverService.SaveSelection(file, _loadedSource ?? Src(), paths);
                Log(string.Format("드라이버 목록 저장: INF {0}개 -> {1}", paths.Count, file));
            }
            catch (Exception ex) { Log("드라이버 목록을 저장하지 못했습니다: " + ex.Message); }
        }

        void ImportSelection()
        {
            using (var dlg = new OpenFileDialog { Title = "드라이버 목록 가져오기", Filter = string.Format("드라이버 목록 (*{0})|*{0}", DriverService.SelectionExt) })
                if (dlg.ShowDialog(this) == DialogResult.OK) OpenSelection(dlg.FileName, false);
        }

        // Several .drvsel files as one list (every INF once), saved by name in the selections folder.
        void MergeSelections()
        {
            string[] files;
            using (var dlg = new OpenFileDialog { Title = "병합할 드라이버 목록 (2개 이상)", Multiselect = true, InitialDirectory = DriverService.SelectionFolder,
                                                 Filter = string.Format("드라이버 목록 (*{0})|*{0}", DriverService.SelectionExt) })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                files = dlg.FileNames;
            }
            if (files.Length < 2) { Dark.Message(this, "병합할 목록을 2개 이상 고르세요 (Ctrl 또는 Shift+클릭).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            List<string> paths, sources;
            try { paths = DriverService.MergeSelections(files, out sources); }
            catch (Exception ex) { Log("드라이버 목록을 병합하지 못했습니다: " + ex.Message); return; }
            // INF paths are relative to the source: lists from other sources only fit if those hold the same packs.
            if (sources.Count > 1 && Dark.Message(this, "목록들의 소스가 다릅니다:\n" + string.Join("\n", sources) + "\n\n첫 소스로 병합할까요?", Text,
                                                  MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            var name = Dark.Ask(this, "드라이버 목록 병합", string.Format("목록 {0}개, INF {1}개를 저장할 이름:", files.Length, paths.Count), "병합");
            if (name == null) return;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                Dark.Message(this, "이름에 쓸 수 없는 글자가 있습니다: " + name, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var file = Path.Combine(DriverService.SelectionFolder, name + DriverService.SelectionExt);
            if (File.Exists(file) && Dark.Message(this, string.Format("'{0}' 목록이 이미 있습니다. 바꿀까요?", name), Text,
                                                  MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try
            {
                DriverService.SaveSelection(file, sources.Count > 0 ? sources[0] : "", paths);
                Log(string.Format("드라이버 목록 병합: {0} -> INF {1}개, {2}", string.Join(", ", files.Select(Path.GetFileName)), paths.Count, file));
            }
            catch (Exception ex) { Log("드라이버 목록을 저장하지 못했습니다: " + ex.Message); }
        }

        // The saved lists, read each time the menu opens.
        void FillSavedMenu()
        {
            _savedMenu.DropDownItems.Clear();
            string dir = DriverService.SelectionFolder;
            var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*" + DriverService.SelectionExt).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList() : new List<string>();
            foreach (var f in files)
            {
                string file = f;
                _savedMenu.DropDownItems.Add(Path.GetFileNameWithoutExtension(file), null, delegate { OpenSelection(file, false); });
            }
            if (files.Count == 0) _savedMenu.DropDownItems.Add(new ToolStripMenuItem("(저장한 목록 없음)") { Enabled = false });
            _savedMenu.DropDownItems.Add(new ToolStripSeparator());
            _savedMenu.DropDownItems.Add("저장 폴더 열기 (이름 바꾸기·지우기)", null, delegate { Directory.CreateDirectory(dir); Process.Start("explorer.exe", "\"" + dir + "\""); });
            Dark.Apply(_selMenu);   // theme the new items
        }

        // Tick the list's INFs instead of the ticks now. A list made from another source offers to
        // read that one first; loaded = the list was waiting for LoadList.
        void OpenSelection(string file, bool loaded)
        {
            string source;
            List<string> paths;
            try { paths = DriverService.LoadSelection(file, out source); }
            catch (Exception ex) { Log("드라이버 목록을 읽지 못했습니다 " + Path.GetFileName(file) + ": " + ex.Message); return; }
            if (!loaded && source.Length > 0 && !string.Equals(source, _loadedSource, StringComparison.OrdinalIgnoreCase) && DriverService.SourceExists(source)
                && (_rows.Count == 0 || Dark.Message(this, string.Format("이 목록은 다른 소스에서 만들었습니다:\n{0}\n\n그 소스를 읽고 체크할까요? (취소: 지금 소스에 체크)", source),
                                                     Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK))
            {
                _source = source;
                _pendingSel = file;
                LoadList();
                return;
            }
            if (_rows.Count == 0)
            {
                if (loaded) { Log("소스에 INF가 없어 드라이버 목록을 체크하지 못했습니다."); return; }
                if (!DriverService.SourceExists(Src())) { Log("드라이버 목록을 쓰려면 먼저 소스를 고르세요."); return; }
                _pendingSel = file;
                LoadList();
                return;
            }
            int now = _ticked.Count(t => t);
            if (!loaded && now > 0 && Dark.Message(this, string.Format("지금 체크한 INF {0}개를 '{1}' 목록(INF {2}개)으로 바꿉니다.", now, Path.GetFileNameWithoutExtension(file), paths.Count),
                                                   Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var want = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _rows.Count; i++)
                if (_ticked[i] = want.Contains(_rows[i].Record.Path)) found.Add(_rows[i].Record.Path);
            _list.Invalidate();
            if (_deviceView) SyncDeviceChecks();
            UpdateStatus();
            var missing = want.Where(p => !found.Contains(p)).ToList();
            Log(string.Format("드라이버 목록 {0}: INF {1}개 중 {2}개 체크{3}", Path.GetFileName(file), want.Count, found.Count,
                              missing.Count == 0 ? "" : string.Format(", 이 소스에 없는 INF {0}개: {1}", missing.Count, string.Join(", ", missing.Take(5)) + (missing.Count > 5 ? ", ..." : ""))));
        }

        async void SaveDeviceList()
        {
            string file;
            using (var dlg = new SaveFileDialog
            {
                Title = "이 PC 장치 목록 저장", FileName = Environment.MachineName + DriverService.DeviceListExt,
                Filter = string.Format("장치 목록 (*{0})|*{0}", DriverService.DeviceListExt), InitialDirectory = DriverService.LastListFolder,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
                DriverService.RememberListFolder(file);
            }
            SetBusy(true, "장치 목록 저장 중...");
            try
            {
                var pc = await Task.Run(() => DriverService.CollectDevices());
                DriverService.SaveDeviceList(file, pc);
                Log(string.Format("장치 목록 저장: {0} ({1}), OEM 드라이버·드라이버 없는 장치 {2}개 -> {3}", pc.Computer, pc.Os, pc.Devices.Count, file));
            }
            catch (Exception ex) { Log("장치 목록을 저장하지 못했습니다: " + ex.Message); }
            SetBusy(false, "");
        }

        // Driver packs into one: the same driver folders once (DriverService.MergePacks).
        void MergePacks()
        {
            using (var dlg = new OpenFileDialog { Title = "병합할 드라이버팩 (2개 이상)", Multiselect = true, Filter = "드라이버 팩 (*.7z;*.zip;*.wim)|*.7z;*.zip;*.wim" })
                if (dlg.ShowDialog(this) == DialogResult.OK) Merge(dlg.FileNames, "팩을");
        }

        // Driver folders into one pack, the same way.
        void MergeFolders()
        {
            var dirs = Dark.PickFolders(this, "병합할 드라이버 폴더 (2개 이상, Ctrl 또는 Shift+클릭)", DriverService.BrowseStart(Src()));
            if (dirs != null) Merge(dirs, "폴더를");
        }

        async void Merge(string[] packs, string what)
        {
            string outFile;
            if (packs.Length < 2) { Dark.Message(this, "병합할 " + what + " 2개 이상 고르세요 (Ctrl 또는 Shift+클릭).", "드라이버팩 병합", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var dlg = new SaveFileDialog { Title = "병합한 드라이버팩 저장", FileName = "merged.7z", InitialDirectory = Path.GetDirectoryName(packs[0]),
                                                 Filter = "7z (권장)|*.7z|zip|*.zip|wim|*.wim" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                outFile = dlg.FileName;
            }
            if (packs.Any(p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(outFile), StringComparison.OrdinalIgnoreCase)))
            {
                Dark.Message(this, "병합할 팩과 다른 파일 이름으로 저장하세요.", "드라이버팩 병합", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetBusy(true, "드라이버팩 병합 중... (팩을 모두 풀어야 해서 오래 걸릴 수 있습니다)");
            Log(string.Format("[드라이버팩 병합] {0} -> {1}", string.Join(", ", packs.Select(Path.GetFileName)), outFile));
            try { await Task.Run(() => DriverService.MergePacks(packs, outFile, line => BeginInvoke((Action)(() => Log("  " + line))))); }
            catch (Exception ex) { Log("드라이버팩을 병합하지 못했습니다: " + ex.Message); }
            SetBusy(false, "");
        }

        async void BuildIndex()
        {
            string src, outDir;
            if (!AskIndexPaths(Src(), out src, out outDir)) return;
            SetBusy(true, "색인 만드는 중...");
            Log("색인 만들기: " + src + " → " + outDir);
            try
            {
                int failed = await Task.Run(() => DriverService.BuildIndexes(src, outDir,
                    line => BeginInvoke((Action)(() => Log("  " + line)))));
                if (!DriverService.IndexDirs.Contains(outDir, StringComparer.OrdinalIgnoreCase)) DriverService.IndexDirs.Add(outDir);
                Log(failed == 0 ? "색인 만들기 완료" : string.Format("색인 만들기 완료 (팩 {0}개 실패, 위 로그 참고)", failed));   // this window's status line shows its own summary
                SetBusy(false, "");
            }
            catch (Exception ex)
            {
                Log("색인 만들기 실패: " + ex.Message);
                SetBusy(false, "");
            }
        }

        // Source (folder or pack file) and output folder; the output follows the source
        // (<source>\indexes) until the user changes it.
        bool AskIndexPaths(string initial, out string src, out string outDir)
        {
            float k = DeviceDpi / 96f;
            using (var dlg = new Form
            {
                Text = "색인 만들기", Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(640 * k), (int)(150 * k)), ShowInTaskbar = false
            })
            {
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Padding = new Padding((int)(12 * k)) };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                var srcBox = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, Text = initial };
                var outBox = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right };
                bool outEdited = false, setting = false;
                Func<string, string> defaultOut = s =>
                {
                    s = s.Trim().Trim('"').TrimEnd('\\');
                    try { return s.Length == 0 ? "" : Path.Combine(Directory.Exists(s) ? s : Path.GetDirectoryName(Path.GetFullPath(s)), "indexes"); }
                    catch (Exception) { return ""; }
                };
                srcBox.TextChanged += delegate { if (!outEdited) { setting = true; outBox.Text = defaultOut(srcBox.Text); setting = false; } };
                outBox.TextChanged += delegate { if (!setting) outEdited = true; };
                outBox.Text = defaultOut(initial);
                outEdited = false;
                Button folder = new Button(), file = new Button(), outFolder = new Button(), ok = new Button(), cancel = new Button();
                Setup(folder, "폴더...", () =>
                {
                    var picked = Dark.PickFolder(dlg, "색인할 드라이버 폴더 (안의 .zip/.7z/.wim 모두)", DriverService.BrowseStart(srcBox.Text));
                    if (picked != null) srcBox.Text = picked;
                });
                Setup(file, "파일...", () =>
                {
                    using (var f = new OpenFileDialog { Title = "색인할 드라이버 팩", Filter = "드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim", InitialDirectory = DriverService.BrowseStart(srcBox.Text) })
                        if (f.ShowDialog(dlg) == DialogResult.OK) srcBox.Text = f.FileName;
                });
                Setup(outFolder, "폴더...", () =>
                {
                    var picked = Dark.PickFolder(dlg, "색인을 저장할 폴더", DriverService.BrowseStart(outBox.Text));
                    if (picked != null) outBox.Text = picked;
                });
                Setup(ok, "만들기", () => { });
                Setup(cancel, "취소", () => { });
                ok.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;
                grid.Controls.Add(new Label { Text = "색인할 소스:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
                grid.Controls.Add(srcBox, 1, 0);
                grid.Controls.Add(folder, 2, 0);
                grid.Controls.Add(file, 3, 0);
                grid.Controls.Add(new Label { Text = "저장할 폴더:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
                grid.Controls.Add(outBox, 1, 1);
                grid.Controls.Add(outFolder, 2, 1);
                grid.Controls.Add(new Label
                {
                    Text = "팩 파일마다 <이름>.drvidx를 저장합니다. 이미 있는 최신 색인은 건너뛰고, SDIO 색인(indexes\\*.bin)이 있으면 그것을 바탕으로 만듭니다.",
                    AutoSize = true, MaximumSize = new Size((int)(600 * k), 0)
                }, 0, 2);
                grid.SetColumnSpan(grid.GetControlFromPosition(0, 2), 4);
                var buttons = Dark.ButtonBar(k, ok, cancel);
                dlg.Controls.Add(grid);
                dlg.Controls.Add(buttons);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, grid.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height + buttons.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);

                src = outDir = null;
                while (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    src = srcBox.Text.Trim().Trim('"');
                    outDir = outBox.Text.Trim().Trim('"');
                    if (src.Length > 0 && DriverService.SourceExists(src) && outDir.Length > 0) return true;
                    Dark.Message(dlg, "색인할 폴더나 팩 파일, 저장할 폴더를 고르세요.", "색인 만들기", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return false;
            }
        }

        // Where SDIO's indexes\<pack>.bin is looked for; saved to the ini (driverpack_creator.ini here; drvinst.exe keeps its own drvinst.ini).
        void EditSdioIndexPlace()
        {
            float k = DeviceDpi / 96f;
            using (var dlg = new Form
            {
                Text = "SDIO 색인 위치", Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(560 * k), 100), ShowInTaskbar = false
            })
            {
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding((int)(12 * k)), AutoSize = true };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                var choices = new[]
                {
                    Tuple.Create(DriverService.SdioIndexPlace.Auto, "자동: 팩 폴더의 indexes\\, 없으면 상위 폴더의 indexes\\ (SDIO 기본 구조)"),
                    Tuple.Create(DriverService.SdioIndexPlace.Same, "팩과 같은 폴더의 indexes\\ 에서만 찾기"),
                    Tuple.Create(DriverService.SdioIndexPlace.Folder, "지정한 폴더에서 찾기:"),
                    Tuple.Create(DriverService.SdioIndexPlace.Off, "SDIO 색인 사용 안 함 (팩을 직접 읽음)"),
                };
                var radios = choices.Select(c => new RadioButton { Text = c.Item2, AutoSize = true, Checked = DriverService.SdioPlace == c.Item1 }).ToArray();
                var folderBox = new TextBox { Text = DriverService.SdioIndexFolder, Anchor = AnchorStyles.Left | AnchorStyles.Right };
                Button browse = new Button(), ok = new Button(), cancel = new Button();
                Setup(browse, "폴더...", () =>
                {
                    var picked = Dark.PickFolder(dlg, "SDIO 색인(*.bin)이 있는 폴더", DriverService.BrowseStart(folderBox.Text));
                    if (picked != null) { folderBox.Text = picked; radios[2].Checked = true; }
                });
                folderBox.TextChanged += delegate { if (folderBox.Focused) radios[2].Checked = true; };
                Setup(ok, "확인", () => { });
                Setup(cancel, "취소", () => { });
                ok.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;
                for (int i = 0; i < radios.Length; i++)
                {
                    grid.Controls.Add(radios[i], 0, grid.RowCount);
                    grid.SetColumnSpan(radios[i], 2);
                    grid.RowCount++;
                    if (i == 2)
                    {
                        folderBox.Margin = new Padding((int)(20 * k), 0, 3, 3);
                        grid.Controls.Add(folderBox, 0, grid.RowCount);
                        grid.Controls.Add(browse, 1, grid.RowCount);
                        grid.RowCount++;
                    }
                }
                var buttons = Dark.ButtonBar(k, ok, cancel);
                dlg.Controls.Add(grid);
                dlg.Controls.Add(buttons);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, grid.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height + buttons.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);

                while (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    var place = choices[Array.FindIndex(radios, r => r.Checked)].Item1;
                    string folder = folderBox.Text.Trim().Trim('"');
                    if (place == DriverService.SdioIndexPlace.Folder && !Directory.Exists(folder))
                    {
                        Dark.Message(dlg, "SDIO 색인 폴더가 없습니다: " + folder, "SDIO 색인 위치", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        continue;
                    }
                    DriverService.SdioPlace = place;
                    DriverService.SdioIndexFolder = folder;
                    try
                    {
                        DriverService.SaveSettings(DriverService.SettingsFile);
                        Log("설정 저장: SDIO 색인 위치 = " + place + (place == DriverService.SdioIndexPlace.Folder ? " (" + folder + ")" : "")
                            + " → " + DriverService.SettingsFile);
                    }
                    catch (Exception ex)
                    {
                        Log("설정을 저장하지 못했습니다(이번 실행에만 적용): " + ex.Message);
                    }
                    return;
                }
            }
        }

        void SetBusy(bool busy, string status)
        {
            foreach (var c in new Control[] { _toolsBtn, _sourceBtn, _pcBtn, _filterBtn, _chips, _selBtn, _search, _showInfs, _listBtn, _format, _split, _make }.Concat(_modeBtns))
                c.Enabled = !busy;
            _showDevices.Enabled = !busy && _picks.Count > 0;
            if (busy) _useCand.Enabled = false;
            UseWaitCursor = busy;
            if (busy) _status.Text = status; else UpdateStatus();
        }

        void Log(string text)
        {
            _log.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, text));
        }
    }
}
