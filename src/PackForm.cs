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
        static string T(string ko) { return Lang.T(ko); }

        sealed class GroupItem
        {
            public string Value; public int Count;
            public override string ToString() { return string.Format("{0} ({1})", Value, Count); }
        }

        static readonly string[] GroupNames = { "OS", T("아키텍처"), T("제공자") };
        static readonly Func<InfSummary, string[]>[] GroupKeys = { s => s.Os, s => s.Arch, s => new[] { s.Provider } };
        static readonly string[] SplitNames = { T("한 파일로"), T("장치 종류별로 나눠서"), T("원본 팩별로 나눠서") };
        // Compression levels: .7z -mx (SDIO's 7 by default), .wim wimlib's compression type (its number = the index; LZX by default).
        static readonly int[] SevenZipMx = { 5, 7 };
        static readonly string[] SevenZipLevels = { T("빠르게"), T("높은 압축률") };
        static readonly string[] WimLevels = { T("압축 안 함"), T("XPRESS (빠르게)"), "LZX", T("LZMS (가장 작게)") };
        int _7zLevel = 1, _wimLevel = 2;
        internal static readonly string[] ModeNames = { T("장치별 최적 1개"), T("설치된 버전 (없으면 최적)"), T("같은 장치용 전부") };   // order = PickMode
        static readonly string[] ModeShort = { T("최적 1개"), T("설치된 버전"), T("같은 장치용 전부") };   // the top bar's segments

        string _source;
        readonly WbButton _sourceBtn = new WbButton { Prefix = T("소스"), Arrow = true }, _tickBtn = new WbButton { Text = T("체크"), Arrow = true },
                          _filterBtn = new WbButton(WbButton.Look.Dashed), _themeBtn = new WbButton(WbButton.Look.Icon), _logBtn = new WbButton(WbButton.Look.Ghost);
        readonly WbButton[] _modeBtns = ModeNames.Select(n => new WbButton(WbButton.Look.Segment)).ToArray();
        readonly ContextMenuStrip _sourceMenu = new ContextMenuStrip(), _tickMenu = new ContextMenuStrip();
        readonly FlowLayoutPanel _chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };   // the filters on, each a button that clears it
        string _chipKey;
        readonly ToolTip _tips = new ToolTip();
        readonly ToolStripMenuItem _clearPcs;
        readonly WbButton _listsBtn = new WbButton { Text = T("목록"), Arrow = true };   // PC lists (.drvlist) and INF lists (.drvsel)
        readonly WbButton _loadBtn = new WbButton(), _installBtn = new WbButton(), _toolsBtn = new WbButton { Text = T("도구"), Arrow = true };
        readonly ContextMenuStrip _toolsMenu = new ContextMenuStrip();

        string _rebuildTarget;   // 내 팩 관리's 다시 만들기: the pack Make offers to write (a split set: <folder>\<set>.ext)
        string[] _rebuildSet;    // a split set's packs: the ones Make does not write again are offered for deletion

        // 내 팩 관리's 다시 만들기: tick the drivers to build the pack from (a driver list, its source read
        // first when it is another), and offer the pack's own name when it is made.
        // pcFiles: the pack's own PC lists (null: none), picked again with its pick mode after the ticks.
        // addSelection: an INF list ticked as well (내 팩 관리's 드라이버 추가).
        internal async void Rebuild(string selectionFile, string pack, string[] pcFiles, PickMode mode, int split = 0, string[] set = null, string addSelection = null)
        {
            _rebuildTarget = pack;
            _rebuildSet = set;
            string ext = Path.GetExtension(pack).ToLowerInvariant();
            int f = _format.Items.Cast<string>().ToList().FindIndex(x => x.StartsWith(ext + " ", StringComparison.Ordinal));
            if (f >= 0) _format.SelectedIndex = f;
            _split.SelectedIndex = split;
            Activate();
            // An earlier pack's PC lists would go into this pack's record: cleared even when this one has none.
            if (_pcs.Count > 0) ClearPcDevices();
            _pendingAdd = null; _pendingPcs = null;
            if (pcFiles != null) SetMode(mode);
            if (!await OpenSelection(selectionFile, false)) { _rebuildTarget = null; _rebuildSet = null; return; }
            // OpenSelection replaces the ticks; the added list and PickForPcs add to them, so they go after it.
            if (addSelection != null) { if (_pendingSel != null) _pendingAdd = addSelection; else await OpenSelection(addSelection, false, true); }
            if (pcFiles != null) { if (_pendingSel != null) _pendingPcs = pcFiles; else PickForPcs(pcFiles); }
            Log(set == null ? string.Format(T("다시 만들기: 체크를 살펴본 뒤 '팩 만들기'를 누르면 {0}로 저장을 권합니다."), Path.GetFileName(pack))
                            : string.Format(T("다시 만들기: 팩 {0}개 한 벌. 체크를 살펴본 뒤 '팩 만들기'를 누르면 {1}_<{2}>로 나눠 만듭니다."),
                                            set.Length, Path.GetFileNameWithoutExtension(pack), split == 1 ? T("장치 종류") : T("원본 팩")));
        }

        // driverpack_creator.exe's install window: the open one, or a new one on this window's source.
        internal void OpenInstall()
        {
            var f = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            if (f == null) { f = new MainForm(Src()); f.Show(this); }
            f.Activate();
        }
        readonly ContextMenuStrip _listsMenu = new ContextMenuStrip();
        readonly ToolStripMenuItem _savedMenu = new ToolStripMenuItem(T("저장한 INF 목록 열기")), _savedAddMenu = new ToolStripMenuItem(T("저장한 INF 목록 더하기"));
        string _pendingSel;   // driver list to tick once the driver list is read
        string _pendingAdd;   // and one to add to those ticks
        readonly HashSet<string> _pcPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // INFs picked for _pcs
        PickMode _pcMode;     // the mode they were picked with (the last pick's)
        readonly ToolStripDropDown _filterDrop = new ToolStripDropDown { Padding = Padding.Empty };
        readonly TextBox _search = new TextBox();
        PickMode _mode = PickMode.Best;

        readonly ListBox _nav;
        readonly CheckBox _hideAbsent = new CheckBox { Text = T("PC에 없는 장치 종류 숨기기"), AutoSize = true, Enabled = false };
        bool _navFilling;
        string _navClass;   // null = every class

        readonly WbButton _showDevices = new WbButton(WbButton.Look.Segment), _showInfs = new WbButton(WbButton.Look.Segment);
        readonly Label _title = new Label { AutoSize = true };
        Dot _dot;
        readonly Label _status = new Label { AutoSize = true, ForeColor = Dark.Muted };
        readonly WbButton _listBtn = new WbButton(WbButton.Look.Ghost) { Text = T("보기"), Arrow = true };   // fold the shown lines (INF view)
        readonly ContextMenuStrip _listMenu = new ContextMenuStrip();
        readonly ListView _list = new ListView();
        readonly ListView _devices = new ListView();
        // The selected PC device's candidate INFs as radio cards on the right (UI 시안 B); a click takes it.
        readonly FlowLayoutPanel _candCards = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Margin = new Padding(0), Height = 0 };
        int _candAt = -1;   // the card clicked (a candidate index of the selected device)
        readonly Label _candCount = new Label { ForeColor = Dark.Muted };
        readonly TableLayoutPanel _devicePanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
        bool _deviceView, _devicesFilling;

        // Right panel (UI 시안 B): what is selected, its candidates, why, where. The labels keep a fixed
        // width and take their height from their text (0 when empty): never hidden.
        readonly Label _inKind = new Label { ForeColor = Dark.Muted }, _inTitle = new Label(), _inSub = new Label { ForeColor = Dark.Muted },
                       _whyCap = new Label { ForeColor = Dark.Muted }, _inWhy = new Label(), _inStats = new Label { ForeColor = Dark.Muted },
                       _pathCap = new Label { ForeColor = Dark.Muted }, _inPath = new Label { ForeColor = Dark.Muted };
        readonly WbButton _openFolder = new WbButton { Px = 36 }, _viewInf = new WbButton { Px = 36 };
        string _openPath;

        readonly DarkCheckedListBox[] _groups = GroupNames.Select(n => new DarkCheckedListBox { CheckOnClick = true, IntegralHeight = false, Dock = DockStyle.Fill }).ToArray();
        readonly Button _clearFilter = new Button();
        readonly WbButton _make = new WbButton(WbButton.Look.Accent), _formatBtn = new WbButton { Arrow = true };
        readonly ContextMenuStrip _formatMenu = new ContextMenuStrip();
        readonly ComboBox _format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox _split = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Label _summary = new Label { AutoSize = true }, _pcNote = new Label { AutoSize = true, ForeColor = Dark.Muted };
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
            Text = T("PackLoom - 드라이버팩 만들기");
            Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 9.75f);   // the mock's 13 px
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(1320 * k), (int)(860 * k));
            MinimumSize = new Size((int)(900 * k), (int)(520 * k));
            StartPosition = FormStartPosition.CenterParent;
            _source = initialSource ?? "";
            _bold = new Font(Font, FontStyle.Bold);
            _nav = Wb.NavList(k);
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyData != (Keys.Control | Keys.F)) return;
                _search.Focus();
                _search.SelectAll();
                e.Handled = e.SuppressKeyPress = true;
            };
            Func<int, int> px = n => (int)(n * k);

            // ---- top bar: title, source, PC lists, pick mode, search, lists, tools, install, theme ----
            Dark.AddMenu(_sourceMenu, T("폴더..."), () =>
            {
                var picked = Dark.PickFolder(this, T("드라이버 폴더 (안의 .zip/.7z/.wim 포함)"), DriverService.BrowseStart(_source));
                if (picked != null) { _source = picked; LoadList(); }
            });
            Dark.AddMenu(_sourceMenu, T("팩 파일..."), () =>
            {
                using (var f = new OpenFileDialog { Title = T("드라이버 팩"), Filter = T("드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim"), InitialDirectory = DriverService.BrowseStart(_source) })
                    if (f.ShowDialog(this) == DialogResult.OK) { _source = f.FileName; LoadList(); }
            });
            Dark.MenuButton(_sourceBtn, _sourceMenu);
            // Pick mode: three segments on one rounded box, the picked one raised (full names in the tooltips).
            var modes = new RoundPanel { Padding = new Padding(px(3)) };
            for (int m = 0; m < ModeNames.Length; m++)
            {
                int mode = m;
                Setup(_modeBtns[m], ModeShort[m], () => SetMode((PickMode)mode));
                _modeBtns[m].Margin = new Padding(0, 0, m < ModeNames.Length - 1 ? px(2) : 0, 0);
                _modeBtns[m].AccessibleName = T("고르는 방식: ") + ModeNames[m];
                _tips.SetToolTip(_modeBtns[m], T("고르는 방식: ") + ModeNames[m]);
                modes.Controls.Add(_modeBtns[m]);
            }
            // 체크 ▾ holds everything that changes the ticks, grouped by what happens to them; 목록 ▾ holds the list files,
            // which never change the ticks. Each group sits under a muted heading.
            Action<ContextMenuStrip, string> heading = (menu, text) =>
            {
                if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripLabel(text) { Tag = Dark.CaptionTag });
            };
            Action pickFolder = () => { var d = PickFolder(string.Format(T("PC 장치 목록(*{0}) 폴더"), DriverService.DeviceListExt)); if (d != null) PickForPcs(DriverService.DeviceListFiles(d).ToArray()); };
            heading(_tickMenu, T("더하기 (지금 체크는 그대로)"));
            Dark.AddMenu(_tickMenu, T("PC 목록 파일 더하기..."), () => PickForPcs(null));
            Dark.AddMenu(_tickMenu, T("PC 목록 폴더 더하기..."), pickFolder);
            _tickMenu.Items.Add(_savedAddMenu);
            Dark.AddMenu(_tickMenu, T("INF 목록 파일 더하기..."), () => ImportSelection(true));
            var tickShown = Dark.AddMenu(_tickMenu, T("보이는 것 모두 체크"), () => SetVisible(true));
            heading(_tickMenu, T("바꾸기 (지금 체크를 지움)"));
            _tickMenu.Items.Add(_savedMenu);
            Dark.AddMenu(_tickMenu, T("INF 목록 파일 열기..."), () => ImportSelection());
            heading(_tickMenu, T("줄이기"));
            Dark.AddMenu(_tickMenu, T("이 PC에 필요한 것만 남기기"), () => PickForPcs(new string[0], true));
            Dark.AddMenu(_tickMenu, T("PC 목록에 필요한 것만 남기기..."), () => PickForPcs(null, true));
            var untickShown = Dark.AddMenu(_tickMenu, T("보이는 것 모두 해제"), () => SetVisible(false));
            _tickMenu.Items.Add(new ToolStripSeparator());
            _clearPcs = Dark.AddMenu(_tickMenu, T("PC 장치 보기 비우기 (체크는 그대로)"), ClearPcDevices);
            _clearPcs.Enabled = false;
            foreach (var m in new[] { _savedMenu, _savedAddMenu }) m.DropDownItems.Add(T("(저장한 목록 없음)"));   // filled when the menu opens
            _tickMenu.Opening += delegate
            {
                FillSavedMenu();
                tickShown.Enabled = untickShown.Enabled = !_deviceView;   // the shown lines are INF lines only
            };
            Dark.MenuButton(_tickBtn, _tickMenu);
            heading(_listsMenu, T("PC 목록 (.drvlist)"));
            Dark.AddMenu(_listsMenu, T("이 PC 목록 저장..."), () => SaveDeviceList(false));
            Dark.AddMenu(_listsMenu, T("이 PC 목록 공유용으로 저장..."), () => SaveDeviceList(true));
            Dark.AddMenu(_listsMenu, T("PC 목록 관리 (합치기·지우기)..."), () => new ListsForm(() => { Activate(); return this; }).Show(this));
            heading(_listsMenu, T("INF 목록 (.drvsel)"));
            Dark.AddMenu(_listsMenu, T("지금 체크를 INF 목록으로 저장..."), SaveSelection);
            Dark.AddMenu(_listsMenu, T("지금 체크를 파일로 내보내기..."), ExportSelection);
            Dark.AddMenu(_listsMenu, T("INF 목록 여러 개 합치기..."), MergeSelections);
            Dark.MenuButton(_listsBtn, _listsMenu);
            _search.AccessibleName = T("찾기");
            _search.HandleCreated += delegate { SendMessage(_search.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, T("장치, INF, 제공자")); };
            _search.TextChanged += delegate { QueueFilter(); };
            var search = new SearchBox(_search) { Size = new Size(px(240), px(34)) };
            Setup(_loadBtn, T("불러오기"), () => LoadList(true));
            _tips.SetToolTip(_loadBtn, T("소스의 드라이버를 모두 읽고, 그 목록을 저장해 다음 실행 때 바로 엽니다."));
            Setup(_installBtn, T("설치 창"), OpenInstall);
            _tips.SetToolTip(_installBtn, T("이 PC에 드라이버를 설치하는 창을 엽니다."));
            Setup(_themeBtn, "", () => { Dark.Toggle(); DriverService.LightTheme = Dark.Light; SaveTheme(); UpdateThemeButton(); });
            UpdateThemeButton();
            Dark.AddMenu(_toolsMenu, T("내 팩 관리..."), () => new MyPacksForm(this).Show(this));
            _toolsMenu.Items.Add(new ToolStripSeparator());
            Dark.AddMenu(_toolsMenu, T("SDIO base 만들기/업데이트..."), () => { using (var f = new BaseForm(wim => { _source = wim; LoadList(); })) f.ShowDialog(this); });
            Dark.AddMenu(_toolsMenu, T("드라이버팩 합치기..."), MergePacks);
            Dark.AddMenu(_toolsMenu, T("드라이버 폴더 합치기..."), MergeFolders);
            _toolsMenu.Items.Add(new ToolStripSeparator());
            Dark.AddMenu(_toolsMenu, T("색인 만들기..."), BuildIndex);
            Dark.AddMenu(_toolsMenu, T("SDIO 색인 위치..."), EditSdioIndexPlace);
            _toolsMenu.Items.Add(new ToolStripSeparator());
            var language = new ToolStripMenuItem(T("언어"));
            foreach (var each in new[] { "auto" }.Concat(Lang.Available()))
            {
                string code = each;
                var item = new ToolStripMenuItem(code == "auto" ? T("자동 (Windows 언어)") : Lang.NameOf(code));
                item.Click += delegate
                {
                    DriverService.Language = code;
                    try { DriverService.SaveSettings(DriverService.SettingsFile); }
                    catch (Exception ex) { Log(T("설정을 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message); return; }
                    Notice(T("언어는 프로그램을 다시 실행하면 바뀝니다."), false);
                };
                language.DropDownItems.Add(item);
                language.DropDownOpening += delegate { item.Checked = code.Equals(DriverService.Language, StringComparison.OrdinalIgnoreCase); };
            }
            _toolsMenu.Items.Add(language);
            Dark.AddMenu(_toolsMenu, T("정보 및 라이선스..."), () => Dark.About(this));
            Dark.MenuButton(_toolsBtn, _toolsMenu);
            var appTitle = new Label { Text = "PackLoom", AutoSize = true, Font = Wb.Ui(this, 15, FontStyle.Bold) };
            var top = Dark.Row(11);
            top.ColumnStyles[5] = new ColumnStyle(SizeType.Percent, 100);
            var topItems = new Control[] { appTitle, _sourceBtn, _loadBtn, _tickBtn, modes, null, search, _listsBtn, _toolsBtn, _installBtn, _themeBtn };
            for (int i = 0; i < topItems.Length; i++)
            {
                if (topItems[i] == null) continue;
                topItems[i].Anchor = AnchorStyles.Left;
                topItems[i].Margin = new Padding(i == 0 ? 0 : px(5), 0, i == 0 ? px(13) : px(5), 0);   // 10 px apart, the title 8 more
                top.Controls.Add(topItems[i], i, 0);
            }
            top.Padding = new Padding(px(16), px(10), px(16), px(10));
            Wb.Edges(top, AnchorStyles.Bottom);
            // Long names (source, PCs, another language) take room from the search box, not from the buttons at the right end.
            Action fitSearch = () =>
            {
                int others = topItems.Where(c => c != null && c != search).Sum(c => c.Width + c.Margin.Horizontal);
                search.Width = Math.Max(px(100), Math.Min(px(240), ClientSize.Width - top.Padding.Horizontal - search.Margin.Horizontal - others));
            };
            foreach (var c in topItems) if (c != null && c != search) c.SizeChanged += delegate { fitSearch(); };
            ClientSizeChanged += delegate { fitSearch(); };

            // Filter drop-down: values checked in one list are OR'ed, lists are AND'ed (10/11 + x64 =
            // drivers for both); the counts follow the other lists' filters.
            for (int g = 0; g < GroupNames.Length; g++) _groups[g].ItemCheck += delegate { QueueFilter(); };   // fires before the check changes
            Setup(_clearFilter, T("조건 지우기"), () =>
            {
                foreach (var lb in _groups)
                    foreach (int j in lb.CheckedIndices.Cast<int>().ToList()) lb.SetItemChecked(j, false);
            });
            var filters = new TableLayoutPanel { ColumnCount = GroupNames.Length, RowCount = 3, Size = new Size(px(660), px(320)), Padding = new Padding(px(8)), BackColor = Dark.Panel };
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
            _filterBtn.Click += delegate { _filterDrop.Show(_filterBtn, new Point(0, _filterBtn.Height)); };

            // ---- left: device classes. PC device view: found / devices; INF view: ticked / INFs ----
            _nav.SelectedIndexChanged += delegate
            {
                if (_navFilling) return;
                var item = _nav.SelectedItem as NavItem;
                _navClass = item == null ? null : item.Key;
                if (_deviceView) FillDevices(); else ApplyFilter();
            };
            _hideAbsent.CheckedChanged += delegate { ApplyFilter(); };
            _hideAbsent.Font = Wb.Ui(this, 12);
            _hideAbsent.ForeColor = Dark.Text2;
            _hideAbsent.Margin = new Padding(px(8), px(12), 0, 0);
            var navCaption = new Label { Text = T("장치 종류"), AutoSize = true, ForeColor = Dark.Muted, Font = Wb.Ui(this, 11, FontStyle.Bold), Margin = new Padding(px(8), 0, 0, px(8)) };
            _nav.Margin = new Padding(0);
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding(px(10), px(14), px(10), px(12)) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(navCaption, 0, 0);
            left.Controls.Add(_nav, 0, 1);
            left.Controls.Add(_hideAbsent, 0, 2);
            Wb.Edges(left, AnchorStyles.Right);

            // ---- center: view switch, the class's title, filter chips, counts; the table ----
            Setup(_showDevices, T("PC 장치"), () => SetView(true));
            Setup(_showInfs, T("모든 INF"), () => SetView(false));
            _showDevices.Enabled = false;
            _showDevices.Margin = new Padding(0, 0, px(2), 0);
            _showInfs.Margin = new Padding(0);
            var viewSeg = new RoundPanel { Padding = new Padding(px(3)) };
            viewSeg.Controls.Add(_showDevices);
            viewSeg.Controls.Add(_showInfs);
            Dark.AddMenu(_listMenu, T("모두 펼치기"), () => { _open.UnionWith(_heads.Select(h => h.Key)); BuildDisplay(); });
            Dark.AddMenu(_listMenu, T("모두 접기"), () => { _open.Clear(); BuildDisplay(); });
            Dark.MenuButton(_listBtn, _listMenu);
            _title.Font = Wb.Ui(this, 14, FontStyle.Bold);
            _status.Font = Wb.Ui(this, 12);
            var bar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 7, Margin = new Padding(0), Padding = new Padding(px(14), px(10), px(14), px(10)) };
            for (int i = 0; i < 7; i++) bar.ColumnStyles.Add(new ColumnStyle(i == 5 ? SizeType.Percent : SizeType.AutoSize, 100));
            var barItems = new Control[] { viewSeg, _title, _chips, _filterBtn, _listBtn, null, _status };
            for (int i = 0; i < barItems.Length; i++)
            {
                if (barItems[i] == null) continue;
                barItems[i].Anchor = i == 6 ? AnchorStyles.Right : AnchorStyles.Left;
                barItems[i].Margin = new Padding(i == 0 ? 0 : px(4), 0, i == 0 ? px(10) : i == 1 ? px(6) : px(4), 0);
                bar.Controls.Add(barItems[i], i, 0);
            }
            Wb.Edges(bar, AnchorStyles.Bottom);

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            // Virtual list with its own check images: setting Checked on 50k real items hangs the window.
            _list.VirtualMode = true;
            _list.StateImageList = Dark.CheckImages(px(16));
            Wb.Table(_list, new[] { 1, 3, 4 }, new[] { 2, 5 }, new[] { .30f, .20f, .15f, .13f, .10f, .12f });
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
                    (_flat ? "" : "    ") + r.Device, FileName(r.Record.Path),   // the pack and folder: 팩 안 경로 on the right
                    r.Provider, Version(r.DriverVer), VerDate(r.DriverVer), string.Join(", ", r.Os) + " · " + string.Join(", ", r.Arch),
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
                else if (hit.Location == ListViewHitTestLocations.StateImage || Wb.OnCheck(_list, hit.Item, e.X)) Toggle(RowsOf(new[] { at }));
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
            _list.Columns.Add(T("장치 종류 / 장치"), px(300));
            _list.Columns.Add("INF", px(200));
            _list.Columns.Add(T("제공자"), px(150));
            _list.Columns.Add(T("버전"), px(130));
            _list.Columns.Add(T("날짜"), px(95));
            _list.Columns.Add(T("대상"), px(130));

            // PC device view: each distinct device with the INF picked for it (its candidates on the right).
            _devices.Dock = DockStyle.Fill;
            _devices.View = View.Details;
            _devices.FullRowSelect = true;
            _devices.HideSelection = false;
            _devices.MultiSelect = false;
            _devices.CheckBoxes = true;
            Wb.Table(_devices, new[] { 1, 3 }, new[] { 2, 4 }, new[] { .36f, .22f, .16f, .16f, .10f });
            _devices.Columns.Add(T("장치"), px(320));
            _devices.Columns.Add("INF", px(200));
            _devices.Columns.Add(T("제공자"), px(140));
            _devices.Columns.Add(T("버전"), px(150));
            _devices.Columns.Add("PC", px(70));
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
            Func<IEnumerable<ListViewItem>> tickable = () => _devices.Items.Cast<ListViewItem>().Where(i => ((DevicePick)i.Tag).Chosen >= 0);
            Dark.HeaderCheck(_devices, () => { var l = tickable().ToList(); int n = l.Count(i => i.Checked); return n == 0 ? 0 : n == l.Count ? 1 : 2; });
            _devices.ColumnClick += (s, e) =>
            {
                if (e.Column != 0 || UseWaitCursor) return;
                bool tick = tickable().Any(i => !i.Checked);
                foreach (var i in tickable().ToList()) i.Checked = tick;
            };
            _devicePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _devicePanel.Controls.Add(_devices, 0, 0);

            var views = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            views.Controls.Add(_list);
            views.Controls.Add(_devicePanel);
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            center.Controls.Add(bar, 0, 0);
            center.Controls.Add(views, 0, 1);

            // ---- right: the selected device (its candidates, why) or INF, where it is; two buttons ----
            Setup(_openFolder, T("폴더 열기"), () => { if (_openPath != null) Process.Start("explorer.exe", "/select,\"" + _openPath + "\""); });
            Setup(_viewInf, T("INF 보기"), () => { if (_openPath != null) Process.Start("notepad.exe", "\"" + _openPath + "\""); });
            _viewInf.Enabled = _openFolder.Enabled = false;
            int wide = px(296);
            _inKind.Font = Wb.Ui(this, 11, FontStyle.Bold);
            _inTitle.Font = Wb.Ui(this, 16, FontStyle.Bold);
            _inSub.Font = _inPath.Font = Wb.Mono(11);
            _candCount.Font = _whyCap.Font = _pathCap.Font = _inWhy.Font = _inStats.Font = Wb.Ui(this, 12);
            _inWhy.ForeColor = Dark.Text3;
            foreach (var l in new[] { _inKind, _inTitle, _inSub, _candCount, _whyCap, _inWhy, _inStats, _pathCap, _inPath })
            {
                l.AutoSize = false;
                l.Width = wide;
                l.Height = 0;
                l.Margin = new Padding(0, 0, 0, px(2));
            }
            _inTitle.Margin = new Padding(0, px(6), 0, px(2));
            foreach (var l in new[] { _candCount, _whyCap, _pathCap }) l.Margin = new Padding(0, px(14), 0, px(6));   // the mock's 14 px between groups
            _inStats.Margin = new Padding(0, px(6), 0, 0);
            _candCards.Width = wide + px(10);   // room for the scroll bar
            var actions = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Bottom, ColumnCount = 2, Margin = new Padding(0), Padding = new Padding(px(16), px(8), px(16), px(16)) };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            _openFolder.Anchor = _viewInf.Anchor = AnchorStyles.Left | AnchorStyles.Right;   // full width, own height
            _openFolder.Margin = new Padding(0, 0, px(4), 0);
            _viewInf.Margin = new Padding(px(4), 0, 0, 0);
            actions.Controls.Add(_openFolder, 0, 0);
            actions.Controls.Add(_viewInf, 1, 0);
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(px(16)), AutoScroll = true };
            foreach (var c in new Control[] { _inKind, _inTitle, _inSub, _candCount, _candCards, _whyCap, _inWhy, _inStats, _pathCap, _inPath })
            {
                right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                right.Controls.Add(c, 0, right.RowStyles.Count - 1);
            }
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var rightPanel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            rightPanel.Controls.Add(right);
            rightPanel.Controls.Add(actions);
            right.BringToFront();   // the fill is laid out after the bottom bar
            Wb.Edges(rightPanel, AnchorStyles.Left);
            Wb.Edges(right, AnchorStyles.Left);
            Wb.Edges(actions, AnchorStyles.Left);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240 * k));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340 * k));
            body.Controls.Add(left, 0, 0);
            body.Controls.Add(center, 1, 0);
            body.Controls.Add(rightPanel, 2, 0);

            // ---- the log (a 0 px row until 로그 opens it: never hidden, it would lose its window) ----
            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.None;   // closed: a 0 px box would still draw its scroll bars' corner
            _log.WordWrap = false;
            _log.Font = new Font("Consolas", 9f);
            _log.Margin = new Padding(0);
            Setup(_logBtn, T("로그 ▸"), () =>
            {
                var rows = ((TableLayoutPanel)_log.Parent).RowStyles;
                bool open = rows[2].Height == 0;
                rows[2] = new RowStyle(SizeType.Absolute, open ? 150 * k : 0);
                _log.ScrollBars = open ? ScrollBars.Both : ScrollBars.None;
                _logBtn.Text = open ? T("로그 ▾") : T("로그 ▸");
                if (open) { _log.SelectionStart = _log.TextLength; _log.ScrollToCaret(); }
            });

            // ---- bottom bar: status dot, what is ticked, the PCs, the log; how to write the pack ----
            // .7z first: zip compresses each file alone, so a pack of many similar driver versions
            // comes out several times larger than the solid 7z it came from (SDIO: 393 MB -> 4.3 GB).
            _format.Items.AddRange(new object[] { ".7z " + T("(작게, 권장)"), ".zip " + T("(호환 좋음, 비슷한 드라이버가 많으면 몇 배 커짐)"), ".wim " + T("(Windows 이미지)") });
            _format.SelectedIndex = 0;
            _split.Items.AddRange(SplitNames);
            _split.SelectedIndex = 0;
            // One menu button for both (the mock's 형식 select); the boxes keep the choice for Make and 다시 만들기.
            var checks = new List<KeyValuePair<ToolStripMenuItem, Func<bool>>>();   // each item and whether it is the choice now
            var levels = new List<KeyValuePair<ToolStripMenuItem, string>>();        // a level item and the format it is for
            for (int f = 0; f < _format.Items.Count; f++) { int at = f; checks.Add(new KeyValuePair<ToolStripMenuItem, Func<bool>>(Dark.AddMenu(_formatMenu, (string)_format.Items[f], () => _format.SelectedIndex = at), () => _format.SelectedIndex == at)); }
            _formatMenu.Items.Add(new ToolStripSeparator());
            for (int f = 0; f < SplitNames.Length; f++) { int at = f; checks.Add(new KeyValuePair<ToolStripMenuItem, Func<bool>>(Dark.AddMenu(_formatMenu, SplitNames[f], () => _split.SelectedIndex = at), () => _split.SelectedIndex == at)); }
            var levelLine = new ToolStripSeparator();
            _formatMenu.Items.Add(levelLine);
            for (int l = 0; l < SevenZipLevels.Length; l++)
            {
                int at = l;
                var item = Dark.AddMenu(_formatMenu, string.Format(T("압축: {0}"), SevenZipLevels[l]), () => { _7zLevel = at; UpdateFormatButton(); });
                checks.Add(new KeyValuePair<ToolStripMenuItem, Func<bool>>(item, () => _7zLevel == at));
                levels.Add(new KeyValuePair<ToolStripMenuItem, string>(item, ".7z"));
            }
            for (int l = 0; l < WimLevels.Length; l++)
            {
                int at = l;
                var item = Dark.AddMenu(_formatMenu, string.Format(T("압축: {0}"), WimLevels[l]), () => { _wimLevel = at; UpdateFormatButton(); });
                checks.Add(new KeyValuePair<ToolStripMenuItem, Func<bool>>(item, () => _wimLevel == at));
                levels.Add(new KeyValuePair<ToolStripMenuItem, string>(item, ".wim"));
            }
            _formatMenu.Opening += delegate
            {
                foreach (var c in checks) c.Key.Checked = c.Value();
                foreach (var l in levels) l.Key.Visible = l.Value == FormatExt();
                levelLine.Visible = levels.Any(l => l.Key.Visible);
            };
            _format.SelectedIndexChanged += delegate { UpdateFormatButton(); };
            _split.SelectedIndexChanged += delegate { UpdateFormatButton(); };
            Dark.MenuButton(_formatBtn, _formatMenu);
            _formatBtn.AccessibleName = T("형식");
            var formatCaption = new Label { Text = T("형식"), AutoSize = true, ForeColor = Dark.Muted, Font = Wb.Ui(this, 12) };
            Setup(_make, T("팩 만들기"), Make);
            _make.MinimumSize = new Size(px(120), 0);
            _summary.Font = Wb.Ui(this, 13);
            _pcNote.Font = Wb.Ui(this, 12);
            var dot = _dot = new Dot { Size = new Size(px(8), px(16)) };
            var bottom = Dark.Row(8);
            bottom.ColumnStyles[4] = new ColumnStyle(SizeType.Percent, 100);
            var bottomItems = new Control[] { dot, _summary, _pcNote, _logBtn, null, formatCaption, _formatBtn, _make };
            for (int i = 0; i < bottomItems.Length; i++)
            {
                if (bottomItems[i] == null) continue;
                bottomItems[i].Anchor = AnchorStyles.Left;
                bottomItems[i].Margin = new Padding(i == 0 ? 0 : px(6), 0, i == 5 ? px(2) : px(6), 0);   // 12 px apart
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
            // The mock's surfaces: bars and the right panel on Panel, the class list and the table on the page color.
            top.BackColor = bottom.BackColor = rightPanel.BackColor = right.BackColor = actions.BackColor = Dark.Panel;
            _nav.BackColor = _list.BackColor = _devices.BackColor = Dark.Back;
            foreach (ToolStrip strip in new ToolStrip[] { _sourceMenu, _tickMenu, _listsMenu, _filterDrop, _toolsMenu, _listMenu, _formatMenu }) Dark.Apply(strip);
            Dark.Apply(filters);
            // Not again when a driver list or PC lists already started a load (it would clear their ticks).
            // At start only the list saved by 불러오기 is opened, while the source is unchanged; packs are not read.
            Shown += delegate { if (_loadedSource == null && !UseWaitCursor && DriverService.SourceExists(Src())) LoadList(false, true); };
            SetMode(PickMode.Best);
            UpdateSource();
            UpdatePcSummary();
            UpdateFormatButton();
            SetView(false);
            ShowInspector(null, -1);
        }

        // "7z · 높은 압축률 · 한 파일로" on the 형식 button.
        void UpdateFormatButton()
        {
            string ext = FormatExt(), level = ext == ".7z" ? SevenZipLevels[_7zLevel] : ext == ".wim" ? WimLevels[_wimLevel] : null;
            _formatBtn.Text = ext.TrimStart('.') + (level == null ? "" : " · " + level) + " · " + SplitNames[Math.Max(0, _split.SelectedIndex)];
        }

        string FormatExt() { return ((string)_format.SelectedItem).Split(' ')[0]; }

        // The compression level for BuildDriverPack: .7z -mx, .wim wimlib's type, -1 for .zip.
        int PackLevel() { return LevelFor(FormatExt()); }
        // The compression level this window is set to for a format (내 팩 관리's 모두 다시 만들기 uses it too).
        internal int LevelFor(string ext) { return ext == ".7z" ? SevenZipMx[_7zLevel] : ext == ".wim" ? _wimLevel : -1; }

        // "03/13/2026,26.10.0.1" -> "26.10.0.1" and "2026-03-13" (the INF's DriverVer).
        static string Version(string driverVer)
        {
            int cut = (driverVer ?? "").IndexOf(',');
            return cut >= 0 ? driverVer.Substring(cut + 1).Trim() : driverVer ?? "";
        }

        static string VerDate(string driverVer)
        {
            int cut = (driverVer ?? "").IndexOf(',');
            string date = cut >= 0 ? driverVer.Substring(0, cut).Trim() : "";
            DateTime d;
            return DateTime.TryParseExact(date, new[] { "MM/dd/yyyy", "M/d/yyyy" }, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d) ? d.ToString("yyyy-MM-dd") : date;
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
            string name = src.Length == 0 ? T("없음") : Path.GetFileName(src.TrimEnd('\\'));
            _sourceBtn.Text = name.Length > 0 ? name : src;
        }

        void SetMode(PickMode mode)
        {
            _mode = mode;
            for (int m = 0; m < ModeNames.Length; m++)
            {
                _modeBtns[m].Set(m == (int)mode);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, string l);

        // The sun switches to light, the moon to dark.
        void UpdateThemeButton()
        {
            _themeBtn.Glyph = Dark.Light ? (Action<Graphics, Rectangle, Color>)Wb.Moon : Wb.Sun;
            _themeBtn.Invalidate();
            _themeBtn.AccessibleName = Dark.Light ? T("다크 모드로 바꾸기") : T("라이트 모드로 바꾸기");
            _tips.SetToolTip(_themeBtn, _themeBtn.AccessibleName);
        }

        void SaveTheme()
        {
            try { DriverService.SaveSettings(DriverService.SettingsFile); }
            catch (Exception ex) { Log(T("테마를 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message); }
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
                var chip = new WbButton(WbButton.Look.Chip) { Text = value + "  ×", Margin = new Padding(0, 0, (int)(6 * DeviceDpi / 96f), 0), AccessibleName = string.Format(T("{0} {1} 조건 지우기"), GroupNames[g], value) };
                chip.Click += delegate { _groups[g].SetItemChecked(j, false); BeginInvoke((Action)UpdateChips); };   // later: not while its own click runs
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
            var sp = _deviceView ? SelectedPick() : null;   // the cards belong to the PC device view
            FillCandidates(sp);
            ShowInspector(sp, sp == null ? -1 : sp.Chosen);
            _showDevices.Set(_deviceView);
            _showInfs.Set(!_deviceView);
            _navClass = null;
            RefreshNav();
            if (_deviceView) FillDevices(); else ApplyFilter();
        }

        // reread: read the source (불러오기) and save its list; else the saved list while the source is
        // unchanged, then the source. savedOnly: the saved list or nothing (at start).
        async void LoadList(bool reread = false, bool savedOnly = false)
        {
            string src = Src();
            UpdateSource();
            if (!DriverService.SourceExists(src))
            {
                Notice(T("드라이버 폴더나 팩 파일(.zip/.7z/.wim)을 고르세요."));
                ClearPending();
                return;
            }
            SetBusy(true, savedOnly ? T("저장한 목록 여는 중...") : T("INF 목록 읽는 중..."));
            var progress = new DriverService.PackProgress { Step = T("INF 목록 읽는 중") };
            var window = new ProgressWindow(this, progress, Text, ShowLog);
            try
            {
                var errors = new List<string>();
                string saveFailed = null;
                bool saved = false;
                var rows = await Task.Run(() =>
                {
                    List<InfRecord> records = null;
                    if (!reread) try { records = DriverService.LoadSourceList(src, errors); } catch (Exception) { }   // unreadable source: read below
                    saved = records != null;
                    if (records == null && !savedOnly)
                    {
                        records = DriverService.ListRecords(src, errors, progress);
                        // A list missing an unreadable pack is not kept: it would open without that pack next time.
                        if (errors.Count == 0) try { DriverService.SaveSourceList(src); } catch (Exception ex) { saveFailed = ex.Message; }
                    }
                    if (records != null) progress.Start(1, 0);   // sorting the rows: nothing to count
                    return records == null ? null : records.AsParallel().Select(DriverService.Summarize).OrderBy(s => s.Record.Path, StringComparer.OrdinalIgnoreCase).ToList();
                });
                if (rows == null)
                {
                    window.Dispose();
                    Log(src + T(": 저장한 목록이 없거나 그 뒤 소스가 바뀌었습니다. '불러오기'를 누르면 읽습니다."));
                    SetBusy(false, "");
                    return;
                }
                window.Dispose();
                foreach (var e in errors) Log(T("건너뜀(읽을 수 없음): ") + e);
                if (saveFailed != null) Log(T("목록을 저장하지 못했습니다(다음 실행 때 다시 읽어야 함): ") + saveFailed);
                else if (errors.Count > 0) Log(T("읽지 못한 팩이나 폴더가 있어 목록을 저장하지 않았습니다."));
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
                _showInfs.Text = string.Format(T("모든 INF ({0:N0})"), rows.Count);
                for (int g = 0; g < _groups.Length; g++)
                {
                    _groups[g].Items.Clear();
                    _groups[g].Items.AddRange(rows.SelectMany(r => GroupKeys[g](r).Distinct(StringComparer.OrdinalIgnoreCase)).GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => g == 0 ? DriverService.OsOrder(x.Key) : 0).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(x => (object)new GroupItem { Value = x.Key, Count = x.Count() }).ToArray());
                }
                UpdatePcSummary();
                SetView(false);
                Log(string.Format(T("{0}: INF {1}개{2}"), src, rows.Count, saved ? T(" (저장한 목록, 다시 읽으려면 '불러오기')") : ""));
                SetBusy(false, "");
                if (_pendingSel != null) { var f = _pendingSel; _pendingSel = null; await OpenSelection(f, true); }
                if (_pendingAdd != null) { var f = _pendingAdd; _pendingAdd = null; await OpenSelection(f, true, true); }
                if (_pendingPcs != null) { var p = _pendingPcs; _pendingPcs = null; PickForPcs(p); }
            }
            catch (Exception ex)
            {
                window.Dispose();
                SetBusy(false, "");
                Notice(T("목록을 읽지 못했습니다: ") + ex.Message);   // after SetBusy, which would put the status back
                ClearPending();
            }
        }

        // Lists waiting for a source that failed to read: left, they would be ticked in the next source read.
        void ClearPending() { _pendingSel = _pendingAdd = null; _pendingPcs = null; }

        // Tick the drivers for the devices in some PCs' device lists (drvinst collect / 이 PC 장치
        // 목록 저장), each PC matched against its own Windows; adds to the ticks already there.
        // files == null: ask for them.
        // keep: pick among the ticked INFs only and untick the rest, as to take from someone's driver list what these
        // PCs need (no files: this PC). Those not signed for the PC's Windows are left out, as shared lists hold old ones.
        async void PickForPcs(string[] files, bool keep = false)
        {
            if (_rows.Count == 0) { Notice(T("먼저 드라이버 목록을 읽으세요.")); return; }
            int had = _ticked.Count(t => t);
            if (keep && had == 0) { Notice(T("체크한 드라이버가 없습니다. 드라이버 목록을 열거나 INF를 먼저 체크하세요.")); return; }
            if (files == null)
                using (var dlg = new OpenFileDialog
                {
                    Title = T("PC 장치 목록 (여러 개 고를 수 있음)"), Multiselect = true,
                    Filter = string.Format(T("장치 목록 (*{0})|*{0}"), DriverService.DeviceListExt), InitialDirectory = DriverService.LastListFolder,
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    files = dlg.FileNames;
                    DriverService.RememberListFolder(files[0]);
                }
            if (files.Length == 0 && !keep) { Log(string.Format(T("장치 목록 파일(*{0})이 없습니다."), DriverService.DeviceListExt)); return; }
            var mode = _mode;
            // Unticked ones as empty records: they match no device, and the others keep their row numbers.
            var none = new InfRecord { Path = "" };
            var records = _rows.Select((r, i) => keep && !_ticked[i] ? none : r.Record).ToList();
            string result = null;
            bool failed = false;
            SetBusy(true, T("PC 장치에 맞는 드라이버 찾는 중..."));
            try
            {
                var lines = new List<string>();
                var report = new List<DevicePick>();
                var pcs = await Task.Run(() => files.Length == 0 ? new List<PcDevices> { DriverService.CollectDevices() } : DriverService.LoadDeviceLists(files, lines.Add));
                var picked = await Task.Run(() => DriverService.PickForPcs(records, pcs, mode, lines.Add, report, keep));
                foreach (var l in lines) Log(l);
                if (keep)
                {
                    // What the signature alone kept out.
                    var unsigned = await Task.Run(() => DriverService.PickForPcs(records, pcs, mode, x => { }).Where(i => !picked.Contains(i)).ToList());
                    if (unsigned.Count > 0)
                        Log(string.Format(T("서명이 PC의 Windows에 맞지 않아 뺀 INF {0}개: {1}"), unsigned.Count,
                                          string.Join(", ", unsigned.Take(10).Select(i => FileName(_rows[i].Record.Path))) + (unsigned.Count > 10 ? " …" : "")));
                    failed = picked.Count == 0;
                    if (failed)
                    {
                        result = unsigned.Count == 0 ? T("체크한 INF 중에 이 장치들에 맞는 것이 없어 체크를 그대로 두었습니다.")
                               : string.Format(T("장치에 맞는 INF {0}개는 서명이 PC의 Windows에 맞지 않습니다. 체크를 그대로 두었습니다."), unsigned.Count);
                        return;
                    }
                    if (_pcs.Count > 0) ClearPcDevices();   // their picks are no longer ticked
                    Array.Clear(_ticked, 0, _ticked.Length);
                    result = string.Format(T("체크한 INF {0}개 중 필요한 {1}개만 남겼습니다 (장치 {2}개 중 {3}개 찾음)."), had, picked.Count,
                                           report.Select(PickKey).Distinct().Count(), report.Where(p => p.Chosen >= 0).Select(PickKey).Distinct().Count())
                           + (unsigned.Count == 0 ? "" : string.Format(T(" 서명이 맞지 않는 {0}개는 뺐습니다."), unsigned.Count));
                }
                int added = picked.Count(i => !_ticked[i]);
                // Kept ones stay "ticked by hand" in the pack's record: a rebuild looks for newer versions of them, not
                // for anything else in the source that fits these PCs.
                foreach (int i in picked) { _ticked[i] = true; if (!keep) _pcPaths.Add(_rows[i].Record.Path); }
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
                if (!keep) Log(string.Format(T("목록 {0}개 ({1}): INF {2}개 선택, 그중 새로 {3}개"), pcs.Count, ModeNames[(int)mode], picked.Count, added));
            }
            catch (Exception ex)
            {
                result = T("PC 목록으로 고르지 못했습니다: ") + ex.Message;
                failed = true;
            }
            finally
            {
                SetBusy(false, "");
                if (result != null) Notice(result, failed);
            }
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
            Log(T("PC 장치 목록을 지웠습니다 (체크한 드라이버는 그대로)."));
        }

        // From the device list window: pick now, or once the driver list is read.
        public void PickWhenLoaded(string[] files)
        {
            if (_rows.Count > 0) { PickForPcs(files); return; }
            _pendingPcs = files;
            Log(string.Format(T("드라이버 목록을 읽으면 PC 장치 목록 {0}개로 고릅니다."), files.Length));
            if (DriverService.SourceExists(Src())) LoadList();
        }

        string PickFolder(string description)
        {
            var picked = Dark.PickFolder(this, description, DriverService.LastListFolder);
            if (picked != null) DriverService.RememberListFolder(picked);
            return picked;
        }

        // One list per Windows and model, written to <folder>\merged (not read back by the folder pick).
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
            _filterBtn.Text = on > 0 ? string.Format(T("+ 조건 ({0})"), on) : T("+ 조건");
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
            _list.Columns[0].Text = flat ? T("장치") : T("장치 종류 / 장치");
            _list.SelectedIndices.Clear();   // while the old indices still mean something
            _heads = heads;
            _display = display.ToArray();
            _anchor = -1;   // its line number means another line now
            // At the top before the size changes, then back: .NET keeps the top line itself when the list is scrolled, and that
            // threw in the field (NullReferenceException in ListView.set_TopItem, the Windows list reporting no top line, as in
            // the install window when its lines fit one page). At the top it does nothing.
            int top = _list.IsHandleCreated && _list.VirtualListSize > 0 ? (int)Dark.SendMessage(_list.Handle, 0x1027 /* LVM_GETTOPINDEX */, IntPtr.Zero, IntPtr.Zero) : 0;
            if (top > 0) _list.EnsureVisible(0);
            _list.VirtualListSize = _display.Length;
            if (top > 0 && _display.Length > 0) { _list.EnsureVisible(_display.Length - 1); _list.EnsureVisible(Math.Min(top, _display.Length - 1)); }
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
                all.Text = T("전체");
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
                items.Add(new NavItem { Text = T("전체"), Count = _visibleAll.Count(i => _ticked[i]) + "/" + _visibleAll.Length.ToString("N0") });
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
            int allPcs = _pcs.SelectMany(DriverService.ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).Count();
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
                var r = p.Chosen >= 0 ? _rows[p.Candidates[p.Chosen].Row] : null;
                var item = new ListViewItem(new[]
                {
                    (p.Device.Name ?? p.Device.HardwareIds.FirstOrDefault()) + (_changed.Contains(p) ? Wb.BadgeSep + T("직접 바꿈") : ""),
                    r != null ? FileName(r.Record.Path) : p.Candidates.Count > 0 ? T("자동으로 고르지 않음") : T("드라이버 없음"),
                    r != null ? r.Provider : "", r != null ? Version(r.DriverVer) : "", pcs + "/" + allPcs,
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

        // One radio card per candidate, best first: version and date, then rank, INF and how it matched,
        // and whether it is signed for this Windows. Clicking one makes it the device's INF.
        void FillCandidates(DevicePick p, int select = -1)
        {
            float k = DeviceDpi / 96f;
            _candCards.SuspendLayout();
            foreach (Control c in _candCards.Controls.Cast<Control>().ToList()) c.Dispose();
            _candAt = p == null ? -1 : select >= 0 ? select : p.Chosen;
            Line(_candCount, p == null ? "" : string.Format(T("후보 INF · {0}개"), p.Candidates.Count));
            int height = (int)(52 * k);
            for (int i = 0; p != null && i < p.Candidates.Count; i++)
            {
                var c = p.Candidates[i];
                int at = i;
                string top = string.Format("{0}  ·  {1}", c.Inf.Version, c.Inf.Date == DateTime.MinValue ? T("날짜 없음") : c.Inf.Date.ToString("yyyy-MM-dd"));
                string bottom = string.Format("{0} · {1}{2}{3}", i == 0 ? T("추천") : string.Format(T("{0}순위"), i + 1), FileName(c.Inf.Path), c.ByHardwareId ? "" : T(" · 호환 ID"),
                                              c.Inf.CatalogOk ? "" : T(" · 이 Windows용 아님"));
                var card = new Button { Text = "", AccessibleRole = AccessibleRole.RadioButton, Tag = at,
                                        AccessibleName = (i == p.Chosen ? T("고름: ") : T("후보: ")) + top + ", " + bottom,
                                        Size = new Size(_candCards.Width - (int)(24 * k), height), Margin = new Padding(3, 2, 3, 4) };
                // After the click returns: taking it refills the cards, this one included.
                card.Click += delegate { _candAt = at; BeginInvoke((Action)UseSelectedCandidate); };
                card.GotFocus += delegate { card.Invalidate(); };
                card.LostFocus += delegate { card.Invalidate(); };
                card.Paint += (s, e) =>
                {
                    var g = e.Graphics;
                    bool on = at == p.Chosen;
                    g.Clear(Dark.Panel);
                    Wb.Box(g, card.ClientRectangle, 8 * k, on ? Dark.CandSel : Dark.Card, on || card.Focused ? Dark.Accent : Dark.Border, card.Focused ? 2 * k : 1);
                    int d = (int)(16 * k);
                    var dot = new Rectangle((int)(10 * k), (int)(11 * k), d, d);
                    Wb.Box(g, dot, d / 2f, Color.Empty, on ? Dark.Accent : Dark.Border2, 1.5f * k);
                    if (on) Wb.Box(g, Rectangle.Inflate(dot, -(int)(4 * k), -(int)(4 * k)), d / 2f, Dark.Accent, Color.Empty, 0);
                    var box = new Rectangle(dot.Right + (int)(10 * k), (int)(8 * k), card.Width - dot.Right - (int)(20 * k), card.Height - (int)(16 * k));
                    var flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                    int half = box.Height / 2;
                    using (var mono = Wb.Mono(12))
                        TextRenderer.DrawText(g, top, mono, new Rectangle(box.Left, box.Top, box.Width, half), Dark.Text, flags | TextFormatFlags.Top);
                    using (var small = Wb.Ui(this, 12))
                        TextRenderer.DrawText(g, bottom, small, new Rectangle(box.Left, box.Top + half, box.Width, box.Height - half),
                                              c.Inf.CatalogOk ? Dark.Muted : Dark.Bad, flags | TextFormatFlags.Bottom);
                };
                Dark.Apply(card);
                _candCards.Controls.Add(card);
            }
            _candCards.Height = p == null ? 0 : Math.Min(p.Candidates.Count, 5) * (height + (int)(6 * k)) + (int)(4 * k);   // up to five, then it scrolls
            _candCards.ResumeLayout();
        }

        // Take the clicked candidate for its device: tick it, untick the old one unless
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
            Log(string.Format("{0}: {1} → {2}", p.Device.Name, old >= 0 ? FileName(_rows[old].Record.Path) : T("없음"), FileName(p.Candidates[at].Inf.Path)));
            FillDevices();
            _list.Invalidate();
            FillCandidates(p, at);
            ShowInspector(p, at);
            if (at < _candCards.Controls.Count) _candCards.Controls[at].Focus();
        }

        // A right-panel label's text; its height follows (0 when empty).
        static void Line(Label l, string text)
        {
            l.Text = text;
            l.Height = text.Length == 0 ? 0 : l.GetPreferredSize(new Size(l.Width, 0)).Height;
        }

        // "sub/DP_LAN.7z|x/y/a.inf" -> "a.inf"
        static string FileName(string path)
        {
            int cut = path.LastIndexOfAny(new[] { '/', '\\', DriverService.PackSep });
            return cut >= 0 ? path.Substring(cut + 1) : path;
        }

        // The right panel: the selected PC device (its chosen candidate and why), or the selected INF.
        void ShowInspector(DevicePick p, int cand, int row = -1)
        {
            if (p != null && cand >= 0) row = p.Candidates[cand].Row;
            var r = row >= 0 ? _rows[row] : null;
            string why, stats;
            if (_deviceView)
            {
                Line(_inKind, T("선택한 장치"));
                Line(_inTitle, p != null ? p.Device.Name : "—");
                Line(_inSub, p != null ? p.Device.HardwareIds.FirstOrDefault() ?? "" : T("PC 장치를 고르면 후보 INF가 여기에 나옵니다."));
                Line(_whyCap, p == null ? "" : T("고른 이유"));
                if (p == null) why = "";
                else if (p.Candidates.Count == 0) why = T("소스에 이 장치에 맞는 INF가 없습니다.");
                else if (cand < 0) why = (DriverService.IsDisk(p.Device) ? T("디스크는 Windows 기본 드라이버로 동작하므로 자동으로 고르지 않습니다. ") : "") + T("후보를 누르면 그 INF로 바꿉니다.");
                else
                {
                    var c = p.Candidates[cand];
                    int n = p.Candidates.Count;
                    why = (cand != p.Chosen ? string.Format(T("후보 {0}개 중 {1}순위입니다."), n, cand + 1)
                           : _changed.Contains(p) ? T("직접 고른 후보입니다.")
                           : cand == 0 ? string.Format(T("후보 {0}개 중 1순위입니다."), n)
                           : T("이 PC에 설치된 버전과 같아서 골랐습니다."))
                        + (c.ByHardwareId ? string.Format(T(" 하드웨어 ID {0}가 정확히 맞습니다."), c.MatchedId)
                                          : string.Format(T(" 호환 ID {0}만 맞습니다."), c.MatchedId))
                        + (c.Inf.CatalogOk ? "" : T(" 카탈로그가 이 Windows용이 아닙니다."));
                }
                int pcs = 0;
                if (p != null) _pickPcs.TryGetValue(p, out pcs);
                stats = p == null ? "" : string.Format(T("대상: {0} · 이 장치가 있는 PC {1}대"), p.Os, pcs);
            }
            else
            {
                Line(_inKind, T("선택한 INF"));
                Line(_inTitle, r != null ? FileName(r.Record.Path) : "—");
                Line(_inSub, r != null ? string.Format("{0} · {1} · {2}", r.Provider, Version(r.DriverVer), VerDate(r.DriverVer)) : T("목록에서 INF를 고르세요."));
                Line(_whyCap, r == null ? "" : T("자세히"));
                why = r == null ? "" : string.Format(T("장치: {0}\r\n종류: {1}\r\nOS: {2}\r\n아키텍처: {3}"), r.Device, r.Class, string.Join(", ", r.Os), string.Join(", ", r.Arch));
                int users = r == null ? 0 : _picks.Count(x => x.Chosen >= 0 && x.Candidates[x.Chosen].Row == row);
                stats = r == null ? "" : users > 0 ? string.Format(T("PC 장치 {0}개가 이 INF를 고름"), users) : (_ticked[row] ? T("체크됨") : T("체크 안 됨"));
            }
            Line(_inWhy, why);
            Line(_inStats, stats);
            Line(_pathCap, r == null ? "" : T("팩 안 경로"));
            Line(_inPath, r == null ? "" : r.Record.Path);
            _openPath = null;
            // A loose INF of a folder source can be shown in Explorer; one inside a pack file cannot.
            if (r != null && r.Record.Path.IndexOf(DriverService.PackSep) < 0 && Directory.Exists(_loadedSource ?? ""))
            {
                var full = Path.Combine(_loadedSource, r.Record.Path.Replace('/', '\\'));
                if (File.Exists(full)) _openPath = full;
            }
            _viewInf.Enabled = _openFolder.Enabled = _openPath != null;
        }

        // PCs, devices found / missing in the bottom bar.
        void UpdatePcSummary()
        {
            if (_pcs.Count == 0)
            {
                _pcNote.Text = T("PC 목록(.drvlist)으로 고르면 장치마다 고른 INF와 이유가 나옵니다.");
                _showDevices.Text = T("PC 장치");
                _showDevices.Enabled = false;
                return;
            }
            int pcs = _pcs.SelectMany(DriverService.ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            int found = _picks.Count(p => p.Chosen >= 0);
            _pcNote.Text = string.Format(T("PC {0}대 · 장치 {1} · 찾음 {2} · 없음 {3}"), pcs, _picks.Count, found, _picks.Count - found);
            _showDevices.Text = string.Format(T("PC 장치 ({0})"), _picks.Count);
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
            Dark.RefreshHeader(_devices);
            // Ticks survive filter changes (combine several filtered picks); say when some are hidden.
            int ticked = _ticked.Count(t => t);
            _title.Text = _navClass ?? T("전체");
            string hidden = "";
            if (_deviceView)
                _status.Text = string.Format(T("장치 {0}개 중 {1}개 선택"), _devices.Items.Count, _devices.Items.Cast<ListViewItem>().Count(i => i.Checked));
            else
            {
                int shown = _visible.Count(i => _ticked[i]);
                _status.Text = string.Format(T("INF {0:N0}개 중 {1:N0}개 선택"), _visible.Length, shown);
                if (ticked > shown) hidden = string.Format(T(" (안 보이는 것 {0:N0}개 포함)"), ticked - shown);
            }
            _summary.Text = string.Format(T("INF {0:N0}개 선택{1}"), ticked, hidden);
            _dot.Failed = false;
            RefreshNav();
        }

        async void Make()
        {
            var picked = Ticked();
            if (picked.Count == 0) { Notice(T("드라이버를 하나 이상 체크하세요.")); return; }
            string ext = FormatExt(), src = _loadedSource;
            int level = PackLevel();
            int mode = _split.SelectedIndex;
            string file;
            using (var dlg = new SaveFileDialog
            {
                Title = mode == 0 ? T("만들 드라이버팩") : T("만들 드라이버팩 (이름 뒤에 _<장치 종류/팩 이름>이 붙습니다)"),
                Filter = string.Format(T("드라이버 팩 (*{0})|*{0}"), ext), OverwritePrompt = mode == 0,
                FileName = _rebuildTarget != null && (mode == 0 || _rebuildSet != null) ? Path.GetFileNameWithoutExtension(_rebuildTarget) + ext : "drivers" + ext,
                InitialDirectory = _rebuildTarget != null ? Path.GetDirectoryName(_rebuildTarget) : DriverService.MyPackFolder,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            _rebuildTarget = null;
            var oldSet = _rebuildSet;
            _rebuildSet = null;
            // Each INF's version, class and device go in the pack's record for 내 팩 관리.
            var info = new Dictionary<string, InfSummary>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in picked) info[s.Record.Path] = s;
            // The PC lists go in the pack too, so 다시 만들기 picks for them again.
            var pcs = _pcPaths.Count == 0 ? null : new PackPcs { Pcs = _pcs.ToList(), Mode = _pcMode, Paths = new HashSet<string>(_pcPaths, StringComparer.OrdinalIgnoreCase) };
            // Output file -> INF paths.
            var jobs = mode == 0 ? new Dictionary<string, List<string>> { { file, picked.Select(s => s.Record.Path).ToList() } }
                : picked.GroupBy(s => mode == 1 ? s.Class : DriverService.SourcePackOf(s.Record.Path, src), StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "_" + DriverService.SafeName(g.Key) + ext),
                                      g => g.Select(s => s.Record.Path).ToList(), StringComparer.OrdinalIgnoreCase);
            if (mode != 0)
            {
                var existing = jobs.Keys.Where(File.Exists).ToList();
                if (existing.Count > 0 && Dark.Message(this, string.Format(T("이미 있는 파일 {0}개를 덮어씁니다:\n{1}"), existing.Count,
                        string.Join("\n", existing.Take(10).Select(Path.GetFileName))), Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                    return;
            }
            SetBusy(true, T("드라이버팩 만드는 중..."));
            var took = System.Diagnostics.Stopwatch.StartNew();
            var progress = new DriverService.PackProgress();
            int[] counts;
            using (new ProgressWindow(this, progress, Text, ShowLog))
            {
                counts = await DriverService.BuildPacks(src, jobs, info, pcs, mode, mode == 0 ? null : Path.GetFileNameWithoutExtension(file), level,
                                                        line => BeginInvoke((Action)(() => Log(line))), progress);
            }
            int failed = counts[0], skipped = counts[1];
            SetBusy(false, "");
            string result = string.Format(T("드라이버팩 {0}개 중 {1}개 만듦"), jobs.Count, jobs.Count - failed - skipped)
                + (skipped > 0 ? string.Format(T(", 바뀌지 않아 건너뜀 {0}개"), skipped) : "") + (failed > 0 ? string.Format(T(", 실패 {0}개"), failed) : "");
            Log(result);
            // Asked for: making takes long enough to walk away, so its end gets a box (with the log a click away).
            if (Dark.Message(this, result + "\n" + string.Format(T("걸린 시간 {0}"), took.Elapsed.ToString(@"h\:mm\:ss")), Text, MessageBoxButtons.YesNo,
                             failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information, MessageBoxDefaultButton.Button2, T("로그 보기"), T("닫기")) == DialogResult.Yes)
                ShowLog();
            // A rebuilt set: its packs not written again (a source pack renamed in the new release, a class gone) are stale.
            if (oldSet != null && failed == 0) DeleteStale(this, oldSet.Where(f => !jobs.ContainsKey(f) && File.Exists(f)).ToList(), Log);
        }

        // A rebuilt set's packs it did not write again: deleted when the user says so.
        internal static void DeleteStale(Form owner, List<string> stale, Action<string> log)
        {
            if (stale.Count == 0) return;
            if (Dark.Message(owner, string.Format(T("예전 팩 {0}개는 이번에 만들지 않았습니다(새 판에서 원본 팩 이름이 바뀜 등). 지울까요?\n\n{1}{2}"), stale.Count,
                                                 string.Join("\n", stale.Take(15).Select(Path.GetFileName)), stale.Count > 15 ? "\n..." : ""),
                             owner.Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            { log(string.Format(T("예전 팩 {0}개를 남겨 둠"), stale.Count)); return; }
            foreach (var f in stale)
                try { File.Delete(f); log(T("지움: ") + f); }
                catch (Exception ex) { log(T("지우지 못함: ") + f + ": " + ex.Message); }
        }

        // ---- driver lists: the ticked INFs saved by name (selections folder), or exported/imported anywhere ----

        List<string> TickedPaths() { return Ticked().Select(r => r.Record.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        bool NothingTicked(List<string> paths)
        {
            if (paths.Count > 0) return false;
            Notice(T("체크한 드라이버가 없습니다. 목록에 넣을 INF를 먼저 체크하세요."));
            return true;
        }

        static string BadName(string name)
        {
            return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? null : T("이름에 쓸 수 없는 글자가 있습니다: ") + "\\ / : * ? \" < > |";
        }

        void SaveSelection()
        {
            var paths = TickedPaths();
            if (NothingTicked(paths)) return;
            var name = Dark.Ask(this, T("드라이버 목록 저장"), string.Format(T("체크한 INF {0}개를 저장할 이름:"), paths.Count), "", BadName);
            if (name == null) return;
            var file = Path.Combine(DriverService.SelectionFolder, name + DriverService.SelectionExt);
            if (File.Exists(file) && Dark.Message(this, string.Format(T("'{0}' 목록이 이미 있습니다. 바꿀까요?"), name), Text,
                                                  MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            WriteSelection(file, paths);
        }

        void ExportSelection()
        {
            var paths = TickedPaths();
            if (NothingTicked(paths)) return;
            using (var dlg = new SaveFileDialog { Title = T("드라이버 목록 내보내기"), FileName = T("드라이버 목록") + DriverService.SelectionExt,
                                                 Filter = string.Format(T("드라이버 목록 (*{0})|*{0}"), DriverService.SelectionExt) })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    DriverService.SaveSharedSelection(dlg.FileName, Ticked().Select(r => r.Record).GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()));
                    Notice(string.Format(T("공유용 드라이버 목록을 저장했습니다: INF {0}개 -> {1}"), paths.Count, dlg.FileName), false);
                }
                catch (Exception ex) { Notice(T("드라이버 목록을 저장하지 못했습니다: ") + ex.Message); }
            }
        }

        void WriteSelection(string file, List<string> paths)
        {
            try
            {
                DriverService.SaveSelection(file, _loadedSource ?? Src(), paths);
                Log(string.Format(T("드라이버 목록 저장: INF {0}개 -> {1}"), paths.Count, file));
            }
            catch (Exception ex) { Log(T("드라이버 목록을 저장하지 못했습니다: ") + ex.Message); }
        }

        // add: the list's INFs ticked as well, the ticks there stay (opens in the saved lists' folder).
        async void ImportSelection(bool add = false)
        {
            using (var dlg = new OpenFileDialog { Title = add ? T("지금 체크에 더할 드라이버 목록") : T("드라이버 목록 가져오기"),
                                                 Filter = string.Format(T("드라이버 목록 (*{0})|*{0}"), DriverService.SelectionExt),
                                                 InitialDirectory = add ? DriverService.SelectionFolder : "" })
                if (dlg.ShowDialog(this) == DialogResult.OK) await OpenSelection(dlg.FileName, false, add);
        }

        // Several .drvsel files as one list (every INF once), saved by name in the selections folder.
        void MergeSelections()
        {
            string[] files;
            using (var dlg = new OpenFileDialog { Title = T("병합할 드라이버 목록 (2개 이상)"), Multiselect = true, InitialDirectory = DriverService.SelectionFolder,
                                                 Filter = string.Format(T("드라이버 목록 (*{0})|*{0}"), DriverService.SelectionExt) })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                files = dlg.FileNames;
            }
            if (files.Length < 2) { Notice(T("병합할 목록을 2개 이상 고르세요 (Ctrl 또는 Shift+클릭).")); return; }
            List<InfRecord> merged;
            List<string> sources;
            try { merged = DriverService.MergeSelections(files, out sources); }
            catch (Exception ex) { Log(T("드라이버 목록을 병합하지 못했습니다: ") + ex.Message); return; }
            var name = Dark.Ask(this, T("드라이버 목록 병합"), string.Format(T("목록 {0}개, INF {1}개를 저장할 이름:"), files.Length, merged.Count), T("병합"), BadName);
            if (name == null) return;
            var file = Path.Combine(DriverService.SelectionFolder, name + DriverService.SelectionExt);
            if (File.Exists(file) && Dark.Message(this, string.Format(T("'{0}' 목록이 이미 있습니다. 바꿀까요?"), name), Text,
                                                  MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try
            {
                // With a shared list among them, what it knows about its INFs is kept.
                if (merged.Any(DriverService.IsKnown)) DriverService.SaveSharedSelection(file, merged);
                else DriverService.SaveSelection(file, sources.Count > 0 ? sources[0] : "", merged.Select(r => r.Path));
                Log(string.Format(T("드라이버 목록 병합: {0} -> INF {1}개, {2}"), string.Join(", ", files.Select(Path.GetFileName)), merged.Count, file));
                // INF paths are relative to the source: lists from other sources only fit if those hold the same packs.
                if (sources.Count > 1) Notice(string.Format(T("목록들의 소스가 달라 첫 소스로 병합했습니다: {0}"), sources[0]), false);
            }
            catch (Exception ex) { Log(T("드라이버 목록을 저장하지 못했습니다: ") + ex.Message); }
        }

        // The saved lists, read each time the menu opens: once to tick instead of the ticks now, once to add to them.
        void FillSavedMenu()
        {
            string dir = DriverService.SelectionFolder;
            var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*" + DriverService.SelectionExt).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList() : new List<string>();
            foreach (var menu in new[] { _savedMenu, _savedAddMenu })
            {
                bool add = menu == _savedAddMenu;
                menu.DropDownItems.Clear();
                foreach (var f in files)
                {
                    string file = f;
                    menu.DropDownItems.Add(Path.GetFileNameWithoutExtension(file), null, async delegate { await OpenSelection(file, false, add); });
                }
                if (files.Count == 0) menu.DropDownItems.Add(new ToolStripMenuItem(T("(저장한 목록 없음)")) { Enabled = false });
                menu.DropDownItems.Add(new ToolStripSeparator());
                menu.DropDownItems.Add(T("저장 폴더 열기 (이름 바꾸기·지우기)"), null, delegate { Directory.CreateDirectory(dir); Process.Start("explorer.exe", "\"" + dir + "\""); });
            }
            Dark.Apply(_tickMenu);   // theme the new items
        }

        // Tick the list's INFs instead of the ticks now, and the closest ones for those this source lacks. A list
        // made from another source here offers to read that one; loaded = the list was waiting for LoadList.
        // False when nothing came of it (cancelled, unreadable).
        async Task<bool> OpenSelection(string file, bool loaded, bool add = false)
        {
            string source;
            List<InfRecord> list;
            try { list = DriverService.LoadSelectionRecords(file, out source); }
            catch (Exception ex) { Notice(T("드라이버 목록을 읽지 못했습니다 ") + Path.GetFileName(file) + ": " + ex.Message); return false; }
            bool other = !loaded && source.Length > 0 && !string.Equals(source, _loadedSource, StringComparison.OrdinalIgnoreCase);
            // Paths in a list are relative to its source: when the loaded source fits them (a copy on another drive,
            // a moved folder, a folder level up or down), tick here without asking; before a load, compare the sources.
            if (other && _rows.Count > 0)
            {
                var here = new HashSet<string>(_rows.Select(r => r.Record.Path), StringComparer.OrdinalIgnoreCase);
                var paths = list.Select(r => r.Path).ToList();
                if (DriverService.FitsHere(source, DriverService.Rebase(paths, here) ?? paths, here))
                {
                    other = false;
                    Log(string.Format(T("목록의 소스({0})와 경로만 다른 같은 소스로 봅니다."), source));
                }
            }
            else if (other && _rows.Count == 0 && DriverService.SameSource(source, Src()))
            {
                other = false;
                Log(string.Format(T("목록의 소스({0})와 지금 소스는 경로만 다른 같은 소스입니다."), source));
            }
            int now = _ticked.Count(t => t);
            other = other && DriverService.SourceExists(source);
            // Adding keeps the ticks here, so it never reads the list's own source instead: similar drivers are ticked.
            if (other && add) Log(string.Format(T("목록의 소스({0})가 달라 지금 소스에서 같거나 비슷한 드라이버를 찾아 더합니다."), source));
            if (other && !add)
            {
                var answer = _rows.Count == 0 ? DialogResult.No
                    : Dark.Message(this, string.Format(T("이 목록은 다른 소스에서 만들었습니다:\n{0}\n\n지금 소스에서 같거나 비슷한 드라이버를 찾아 체크할 수 있습니다."), source)
                                         + (now > 0 && !add ? string.Format(T("\n지금 체크한 INF {0}개는 목록으로 바뀝니다."), now) : ""),
                                   Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, yes: T("비슷한 드라이버로 체크"), no: T("원래 소스 읽기"));
                if (answer == DialogResult.Cancel) return false;
                if (answer == DialogResult.No)
                {
                    _source = source;
                    _pendingSel = file;
                    LoadList();
                    return true;
                }
            }
            if (_rows.Count == 0)
            {
                if (loaded) { Log(T("소스에 INF가 없어 드라이버 목록을 체크하지 못했습니다.")); return false; }
                if (!DriverService.SourceExists(Src())) { Log(T("드라이버 목록을 쓰려면 먼저 소스를 고르세요.")); return false; }
                _pendingSel = file;
                LoadList();
                return true;
            }
            if (!loaded && !other && !add && now > 0 && Dark.Message(this, string.Format(T("지금 체크한 INF {0}개를 '{1}' 목록(INF {2}개)으로 바꿉니다."), now, Path.GetFileNameWithoutExtension(file), list.Count),
                                                   Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return false;
            SetBusy(true, T("드라이버 목록을 소스와 맞추는 중..."));
            ListFit fit = null;
            string failed = null;
            var rows = _rows;
            // An own list holds paths only: its source, when it is here, knows the hardware IDs to go by.
            try { fit = await Task.Run(() => DriverService.FitList(other ? DriverService.RecordsOf(list, source) : list, rows.Select(r => r.Record).ToList())); }
            catch (Exception ex) { failed = ex.Message; }
            SetBusy(false, "");
            if (failed != null) { Notice(T("드라이버 목록을 소스와 맞추지 못했습니다: ") + failed); return false; }
            int added = 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                bool on = fit.Paths.Contains(_rows[i].Record.Path);
                if (on && !_ticked[i]) added++;
                _ticked[i] = on || (add && _ticked[i]);
            }
            _list.Invalidate();
            if (_deviceView) SyncDeviceChecks();
            UpdateStatus();
            if (fit.Similar.Count > 0) Log(T("비슷한 드라이버로 바꿈:") + "\r\n  " + string.Join("\r\n  ", fit.Similar));
            if (fit.Missing.Count > 0) Log(T("이 소스에서 찾지 못함:") + "\r\n  " + string.Join("\r\n  ", fit.Missing));
            Notice(string.Format(T("목록의 INF {0}개: 그대로 {1}개"), fit.Total, fit.Exact)
                   + (fit.Similar.Count > 0 ? string.Format(T(", 비슷한 것 {0}개"), fit.Similar.Count) : "")
                   + (fit.Older > 0 ? string.Format(T("(더 오래된 버전 {0}개)"), fit.Older) : "")
                   + (fit.Missing.Count > 0 ? string.Format(T(", 못 찾음 {0}개"), fit.Missing.Count) : "")
                   + (add ? string.Format(T(" · 새로 체크 {0}개"), added) : ""), fit.Missing.Count > 0);
            return true;
        }

        // share: to give to others (DriverService.ForSharing).
        async void SaveDeviceList(bool share)
        {
            string file;
            using (var dlg = new SaveFileDialog
            {
                Title = T("이 PC 장치 목록 저장"), FileName = (share ? T("PC 장치 목록 (공유용)") : Environment.MachineName) + DriverService.DeviceListExt,
                Filter = string.Format(T("장치 목록 (*{0})|*{0}"), DriverService.DeviceListExt), InitialDirectory = DriverService.LastListFolder,
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
                DriverService.RememberListFolder(file);
            }
            SetBusy(true, T("장치 목록 저장 중..."));
            string failed = null;
            try
            {
                var pc = await Task.Run(() => DriverService.CollectDevices());
                if (share) pc = DriverService.ForSharing(pc);
                DriverService.SaveDeviceList(file, pc);
                Log(string.Format(T("장치 목록 저장: {0} ({1}), OEM 드라이버·드라이버 없는 장치 {2}개 -> {3}"), pc.Computer, pc.Os, pc.Devices.Count, file));
            }
            catch (Exception ex) { failed = T("장치 목록을 저장하지 못했습니다: ") + ex.Message; }
            SetBusy(false, "");
            if (failed != null) Notice(failed);
        }

        // Driver packs into one: the same driver folders once (DriverService.MergePacks).
        void MergePacks()
        {
            using (var dlg = new OpenFileDialog { Title = T("병합할 드라이버팩 (2개 이상)"), Multiselect = true, Filter = T("드라이버 팩 (*.7z;*.zip;*.wim)|*.7z;*.zip;*.wim") })
                if (dlg.ShowDialog(this) == DialogResult.OK) Merge(dlg.FileNames, T("병합할 팩을 2개 이상 고르세요 (Ctrl 또는 Shift+클릭)."));
        }

        // Driver folders into one pack, the same way.
        void MergeFolders()
        {
            var dirs = Dark.PickFolders(this, T("병합할 드라이버 폴더 (2개 이상, Ctrl 또는 Shift+클릭)"), DriverService.BrowseStart(Src()));
            if (dirs != null) Merge(dirs, T("병합할 폴더를 2개 이상 고르세요 (Ctrl 또는 Shift+클릭)."));
        }

        async void Merge(string[] packs, string tooFew)
        {
            string outFile;
            if (packs.Length < 2) { Notice(tooFew); return; }
            using (var dlg = new SaveFileDialog { Title = T("병합한 드라이버팩 저장"), FileName = "merged.7z", InitialDirectory = Path.GetDirectoryName(packs[0]),
                                                 Filter = T("7z (권장)|*.7z|zip|*.zip|wim|*.wim") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                outFile = dlg.FileName;
            }
            if (packs.Any(p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(outFile), StringComparison.OrdinalIgnoreCase)))
            {
                Notice(T("병합할 팩과 다른 파일 이름으로 저장하세요."));
                return;
            }
            SetBusy(true, T("드라이버팩 병합 중... (팩을 모두 풀어야 해서 오래 걸릴 수 있습니다)"));
            Log(string.Format(T("[드라이버팩 병합] {0} -> {1}"), string.Join(", ", packs.Select(Path.GetFileName)), outFile));
            var progress = new DriverService.PackProgress();
            string failed = null;
            using (new ProgressWindow(this, progress, Text, ShowLog))
            {
                try { await Task.Run(() => DriverService.MergePacks(packs, outFile, line => BeginInvoke((Action)(() => Log("  " + line))), progress)); }
                catch (Exception ex) { failed = T("드라이버팩을 병합하지 못했습니다: ") + ex.Message; }
            }
            SetBusy(false, "");
            if (failed != null) Notice(failed);
        }

        async void BuildIndex()
        {
            string src, outDir;
            if (!AskIndexPaths(Src(), out src, out outDir)) return;
            SetBusy(true, T("색인 만드는 중..."));
            Log(T("색인 만들기: ") + src + " → " + outDir);
            var progress = new DriverService.PackProgress { Step = T("색인 만드는 중") };
            var window = new ProgressWindow(this, progress, Text, ShowLog);
            try
            {
                int failed = await Task.Run(() => DriverService.BuildIndexes(src, outDir,
                    line => BeginInvoke((Action)(() => Log("  " + line))), progress));
                window.Dispose();
                if (!DriverService.IndexDirs.Contains(outDir, StringComparer.OrdinalIgnoreCase)) DriverService.IndexDirs.Add(outDir);
                SetBusy(false, "");
                if (failed == 0) Log(T("색인 만들기 완료"));
                else Notice(string.Format(T("색인 만들기 완료 (팩 {0}개 실패, 위 로그 참고)"), failed));
            }
            catch (Exception ex)
            {
                window.Dispose();
                SetBusy(false, "");
                Notice(T("색인 만들기 실패: ") + ex.Message);
            }
        }

        // Source (folder or pack file) and output folder; the output follows the source
        // (<source>\indexes) until the user changes it.
        bool AskIndexPaths(string initial, out string src, out string outDir)
        {
            float k = DeviceDpi / 96f;
            using (var dlg = new Form
            {
                Text = T("PackLoom - 색인 만들기"), Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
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
                Setup(folder, T("폴더..."), () =>
                {
                    var picked = Dark.PickFolder(dlg, T("색인할 드라이버 폴더 (안의 .zip/.7z/.wim 모두)"), DriverService.BrowseStart(srcBox.Text));
                    if (picked != null) srcBox.Text = picked;
                });
                Setup(file, T("파일..."), () =>
                {
                    using (var f = new OpenFileDialog { Title = T("색인할 드라이버 팩"), Filter = T("드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim"), InitialDirectory = DriverService.BrowseStart(srcBox.Text) })
                        if (f.ShowDialog(dlg) == DialogResult.OK) srcBox.Text = f.FileName;
                });
                Setup(outFolder, T("폴더..."), () =>
                {
                    var picked = Dark.PickFolder(dlg, T("색인을 저장할 폴더"), DriverService.BrowseStart(outBox.Text));
                    if (picked != null) outBox.Text = picked;
                });
                Setup(ok, T("만들기"), () => { });
                Setup(cancel, T("취소"), () => { });
                ok.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;
                grid.Controls.Add(new Label { Text = T("색인할 소스:"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
                grid.Controls.Add(srcBox, 1, 0);
                grid.Controls.Add(folder, 2, 0);
                grid.Controls.Add(file, 3, 0);
                Label badSrc = Dark.ErrorLabel((int)(480 * k)), badOut = Dark.ErrorLabel((int)(480 * k));
                grid.Controls.Add(badSrc, 1, 1);
                grid.SetColumnSpan(badSrc, 3);
                grid.Controls.Add(new Label { Text = T("저장할 폴더:"), AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
                grid.Controls.Add(outBox, 1, 2);
                grid.Controls.Add(outFolder, 2, 2);
                grid.Controls.Add(badOut, 1, 3);
                grid.SetColumnSpan(badOut, 3);
                grid.Controls.Add(new Label
                {
                    Text = T("팩 파일과 풀어 둔 SDIO 팩 폴더(DP_..._26111)마다 <이름>.drvidx를 저장합니다. 이미 있는 최신 색인은 건너뛰고, SDIO 색인(indexes\\*.bin)이 있으면 그것을 바탕으로 만듭니다."),
                    AutoSize = true, MaximumSize = new Size((int)(600 * k), 0)
                }, 0, 4);
                grid.SetColumnSpan(grid.GetControlFromPosition(0, 4), 4);
                var buttons = Dark.ButtonBar(k, ok, cancel);
                dlg.Controls.Add(grid);
                dlg.Controls.Add(buttons);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, grid.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height + buttons.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);

                Func<TextBox, string> path = b => b.Text.Trim().Trim('"');
                Dark.Require(dlg, () => path(srcBox).Length == 0 || !DriverService.SourceExists(path(srcBox)) ? Tuple.Create(badSrc, (Control)srcBox, T("색인할 폴더나 팩 파일을 고르세요."))
                                      : path(outBox).Length == 0 ? Tuple.Create(badOut, (Control)outBox, T("저장할 폴더를 고르세요.")) : null);
                bool made = dlg.ShowDialog(this) == DialogResult.OK;
                src = path(srcBox);
                outDir = path(outBox);
                return made;
            }
        }

        // Where SDIO's indexes\<pack>.bin is looked for; saved to the ini (driverpack_creator.ini here; drvinst.exe keeps its own drvinst.ini).
        void EditSdioIndexPlace()
        {
            float k = DeviceDpi / 96f;
            using (var dlg = new Form
            {
                Text = T("PackLoom - SDIO 색인 위치"), Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(560 * k), 100), ShowInTaskbar = false
            })
            {
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding((int)(12 * k)), AutoSize = true };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                var choices = new[]
                {
                    Tuple.Create(DriverService.SdioIndexPlace.Auto, T("자동: 팩 폴더의 indexes\\, 없으면 상위 폴더의 indexes\\ (SDIO 기본 구조)")),
                    Tuple.Create(DriverService.SdioIndexPlace.Same, T("팩과 같은 폴더의 indexes\\ 에서만 찾기")),
                    Tuple.Create(DriverService.SdioIndexPlace.Folder, T("지정한 폴더에서 찾기:")),
                    Tuple.Create(DriverService.SdioIndexPlace.Off, T("SDIO 색인 사용 안 함 (팩을 직접 읽음)")),
                };
                var radios = choices.Select(c => new RadioButton { Text = c.Item2, AutoSize = true, Checked = DriverService.SdioPlace == c.Item1 }).ToArray();
                var folderBox = new TextBox { Text = DriverService.SdioIndexFolder, Anchor = AnchorStyles.Left | AnchorStyles.Right };
                var badFolder = Dark.ErrorLabel((int)(480 * k));
                Button browse = new Button(), ok = new Button(), cancel = new Button();
                Setup(browse, T("폴더..."), () =>
                {
                    var picked = Dark.PickFolder(dlg, T("SDIO 색인(*.bin)이 있는 폴더"), DriverService.BrowseStart(folderBox.Text));
                    if (picked != null) { folderBox.Text = picked; radios[2].Checked = true; }
                });
                folderBox.TextChanged += delegate { if (folderBox.Focused) radios[2].Checked = true; };
                Setup(ok, T("확인"), () => { });
                Setup(cancel, T("취소"), () => { });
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
                        badFolder.Margin = folderBox.Margin;
                        grid.Controls.Add(badFolder, 0, grid.RowCount);
                        grid.SetColumnSpan(badFolder, 2);
                        grid.RowCount++;
                    }
                }
                var buttons = Dark.ButtonBar(k, ok, cancel);
                dlg.Controls.Add(grid);
                dlg.Controls.Add(buttons);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, grid.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height + buttons.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);

                var place = DriverService.SdioIndexPlace.Auto;
                string folder = null;
                Dark.Require(dlg, () =>
                {
                    place = choices[Array.FindIndex(radios, r => r.Checked)].Item1;
                    folder = folderBox.Text.Trim().Trim('"');
                    return place == DriverService.SdioIndexPlace.Folder && !Directory.Exists(folder)
                        ? Tuple.Create(badFolder, (Control)folderBox, T("SDIO 색인 폴더가 없습니다: ") + folder) : null;
                });
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    DriverService.SdioPlace = place;
                    DriverService.SdioIndexFolder = folder;
                    try
                    {
                        DriverService.SaveSettings(DriverService.SettingsFile);
                        Log(T("설정 저장: SDIO 색인 위치 = ") + place + (place == DriverService.SdioIndexPlace.Folder ? " (" + folder + ")" : "")
                            + " → " + DriverService.SettingsFile);
                    }
                    catch (Exception ex)
                    {
                        Log(T("설정을 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message);
                    }
                }
            }
        }

        void SetBusy(bool busy, string status)
        {
            foreach (var c in new Control[] { _toolsBtn, _sourceBtn, _loadBtn, _tickBtn, _filterBtn, _chips, _listsBtn, _search, _showInfs, _listBtn, _formatBtn, _make }.Concat(_modeBtns))
                c.Enabled = !busy;
            _showDevices.Enabled = !busy && _picks.Count > 0;
            UseWaitCursor = busy;
            if (busy) _status.Text = status; else UpdateStatus();
        }

        // Something to do first (a red dot) or to know: in the status line until the next change, not in a box.
        void Notice(string text, bool problem = true)
        {
            Log(text);
            _summary.Text = text;
            _dot.Failed = problem;
        }

        void ShowLog()
        {
            if (((TableLayoutPanel)_log.Parent).RowStyles[2].Height == 0) _logBtn.PerformClick();   // opens it, at the end
            else { _log.SelectionStart = _log.TextLength; _log.ScrollToCaret(); }
        }

        void Log(string text)
        {
            _log.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, text));
        }
    }
}
