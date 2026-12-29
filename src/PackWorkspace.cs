using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    sealed partial class PackForm
    {
        readonly ContextMenuStrip _addMenu = new ContextMenuStrip(), _packMenu = new ContextMenuStrip();
        readonly WbButton _addBtn = new WbButton { Text = T("드라이버 추가"), Arrow = true };
        readonly WbButton _selectedTab = new WbButton(WbButton.Look.Segment);
        readonly WbMetric[] _metrics = new WbMetric[4];
        readonly ListView _changes = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, ShowItemToolTips = true };
        Control _workspaceHead, _checkout;
        bool _selectedOnly, _missingOnly, _syncingOutput;
        readonly ComboBox _level = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Label _destination = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        readonly CheckBox _checkFiles = new CheckBox { Text = T("바뀐 파일 검사"), AutoSize = true, Anchor = AnchorStyles.Left };
        readonly WbButton _estimate = new WbButton(WbButton.Look.Ghost);
        string _target;
        int _changeIndex = -1;
        readonly List<string[]> _delta = new List<string[]>();

        Control Workspace(Control middle, Control tabs, Control search, Control details, Func<int,int> px)
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
            page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var head = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true, Margin = Padding.Empty };
            _workspaceHead = head;
            var cards = new TableLayoutPanel { ColumnCount = 4, Height = px(82), Dock = DockStyle.Top, Margin = Padding.Empty,
                Padding = new Padding(px(11), px(12), px(11), px(6)) };
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                var card = _metrics[i] = new WbMetric { Index = i, Margin = new Padding(px(5), 0, px(5), 0) };
                card.Click += delegate { OpenMetric(index); };
                cards.Controls.Add(card, i, 0);
            }
            var summaries = new WbButton(WbButton.Look.Segment) { Text = T("현황") };
            var inspector = new WbButton(WbButton.Look.Segment) { Text = T("상세") };
            bool? showCards = null, showDetails = null;
            Action fit = () =>
            {
                bool expanded = showCards ?? ClientSize.Height >= px(680);
                bool side = showDetails ?? ClientSize.Width >= px(1200);
                cards.Visible = expanded;
                summaries.Set(expanded);
                inspector.Set(side);
                _body.ColumnStyles[0].Width = px(ClientSize.Width < px(1150) ? 188 : 222);
                _body.ColumnStyles[2].Width = side ? px(340) : 0;
                details.Visible = side;
                search.Width = px(ClientSize.Width < px(1150) ? 165 : 240);
                _pcBtn.Prefix = ClientSize.Width < px(1150) ? null : T("선택 관리");
                _pcBtn.Text = ClientSize.Width < px(1150) ? T("선택 관리") : ModeShort[(int)_mode];
            };
            summaries.Click += delegate { showCards = !summaries.On; fit(); };
            inspector.Click += delegate { showDetails = !inspector.On; fit(); };
            ClientSizeChanged += delegate { fit(); };
            fit();
            var row = Dark.Row(5);
            row.Padding = new Padding(px(13), px(6), px(13), px(6));
            row.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100);
            row.Controls.Add(tabs, 0, 0);
            row.Controls.Add(search, 2, 0);
            row.Controls.Add(summaries, 3, 0);
            row.Controls.Add(inspector, 4, 0);
            Wb.Edges(row, AnchorStyles.Bottom);
            _checkout = OutputSettings(px);
            head.Controls.Add(cards, 0, 0);
            head.Controls.Add(row, 0, 1);
            head.Controls.Add(_checkout, 0, 2);
            head.Controls.Add(_changes, 0, 3);
            for (int i = 0; i < 4; i++) head.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _changes.Height = px(138);
            _changes.Dock = DockStyle.Top;
            _changes.Visible = false;
            Wb.Table(_changes, new[] { 1, 2 }, new[] { 3 }, new[] { .25f, .19f, .19f, .37f });
            foreach (string name in new[] { "INF", T("팩에 든 버전"), T("이번에 담을 버전"), T("팩 안 경로") }) _changes.Columns.Add(name, 100);
            page.Controls.Add(head, 0, 0);
            page.Controls.Add(middle, 0, 1);
            return page;
        }

        string SelectionLabel(int i)
        {
            return !_ticked[i] ? "" : _pcTicked.Contains(_rows[i].Record.Path) ? T("PC 자동") : T("직접 선택");
        }

        IEnumerable<string> PickComputers(DevicePick pick)
        {
            string key = string.Join(";", pick.Device.HardwareIds);
            return _pcs.Where(pc => pc.Os.ToString() == pick.Os.ToString() &&
                pc.Devices.Any(d => string.Join(";", d.HardwareIds) == key)).SelectMany(DriverService.ComputersOf);
        }

        void OpenMetric(int index)
        {
            if (_made != null && index > 0)
            {
                _changeIndex = _changeIndex == index ? -1 : index;
                RefreshMetrics(_ticked.Count(t => t));
                return;
            }
            _search.Clear();
            if (_made != null) { _state = null; SetView(true); }
            else if (index >= 2) SetView(true, false, false, index == 3);
            else
            {
                foreach (var lb in _groups)
                    foreach (int j in lb.CheckedIndices.Cast<int>().ToList()) lb.SetItemChecked(j, false);
                _hideAbsent.Checked = false;
                SetView(false, false, index == 1);
            }
        }

        void RefreshMetrics(int ticked)
        {
            _make.Enabled = !UseWaitCursor && ticked > 0;
            _showPlan.Visible = PlanOn();
            string[] titles;
            int[] values;
            if (_made == null)
            {
                _changeIndex = -1;
                titles = new[] { T("전체 INF"), T("선택한 INF"), T("대상 PC"), T("미발견 장치") };
                values = new[] { _rows.Count, ticked, _pcs.SelectMany(DriverService.ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).Count(), _picks.Count(p => p.Chosen < 0) };
            }
            else
            {
                titles = new[] { T("기존 INF"), T("새로 추가"), T("버전 변경"), T("제외 예정") };
                values = CompareSelection();
            }
            for (int i = 0; i < 4; i++)
            {
                var card = _metrics[i];
                card.Text = titles[i];
                card.Count = values[i];
                card.Enabled = _made != null || i < 2 || _picks.Count > 0;
                card.Active = _made != null ? _changeIndex == i || i == 0 && _changeIndex < 0 && _deviceView :
                    !_planView && i == (_deviceView ? (_missingOnly ? 3 : 2) : _selectedOnly ? 1 : 0);
                card.AccessibleName = titles[i] + " " + values[i].ToString("N0");
                card.Invalidate();
            }
            _changes.Visible = _changeIndex > 0;
            if (_changeIndex > 0)
            {
                _changes.BeginUpdate();
                _changes.Items.Clear();
                foreach (var cells in _delta) _changes.Items.Add(new ListViewItem(cells) { ToolTipText = cells[3] });
                _changes.EndUpdate();
                Wb.Fit(_changes);
            }
        }

        // The pack folder's version differs in each SDIO release: "drivers/DP_LAN_26111/x/a.inf" -> "DP_LAN/x/a.inf".
        static readonly Regex PackVersion = new Regex(@"^(?:.*/)?(DP_[^/]+)_\d{5}/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Each selected INF with the pack's own it stands for, the surest match first: the same path, the same path in another
        // release, the same name and version, then a name only one INF left on each side has.
        int[] CompareSelection()
        {
            var old = _made.Set.SelectMany(m => m.Infs).ToList();
            var now = Ticked().Select(r => new PackEntry { PackPath = DriverService.PackPathOf(r.Record.Path), DriverVer = r.DriverVer }).ToList();
            var result = new[] { old.Count, 0, 0, 0 };
            _delta.Clear();
            Action<int, PackEntry, PackEntry> add = (key, was, isNow) =>
            {
                result[key]++;
                if (_changeIndex == key) _delta.Add(new[] { FileName((isNow ?? was).PackPath), was == null ? "—" : was.DriverVer, isNow == null ? "—" : isNow.DriverVer, (isNow ?? was).PackPath });
            };
            var keys = new Func<PackEntry, string>[] { e => e.PackPath, e => PackVersion.Replace(e.PackPath, "$1/"), e => FileName(e.PackPath) + "|" + e.DriverVer, e => FileName(e.PackPath) };
            for (int k = 0; k < keys.Length; k++)
            {
                var left = old.GroupBy(keys[k], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => new Queue<PackEntry>(g), StringComparer.OrdinalIgnoreCase);
                var once = k < keys.Length - 1 ? null : new HashSet<string>(now.GroupBy(keys[k], StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1).Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
                var rest = new List<PackEntry>();
                foreach (var e in now)
                {
                    string key = keys[k](e);
                    Queue<PackEntry> same;
                    if (!left.TryGetValue(key, out same) || same.Count == 0 || once != null && (same.Count > 1 || !once.Contains(key))) { rest.Add(e); continue; }
                    var was = same.Dequeue();
                    if (was.DriverVer != e.DriverVer) add(2, was, e);
                }
                now = rest;
                old = left.Values.SelectMany(q => q).ToList();
            }
            foreach (var e in now) add(1, null, e);
            foreach (var e in old) add(3, e, null);
            return result;
        }

        Control OutputSettings(Func<int,int> px)
        {
            var panel = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 6, Margin = Padding.Empty, Padding = new Padding(px(14), px(6), px(14), px(6)) };
            var captions = new[] { T("파일 형식"), T("압축"), T("나누기") };
            var boxes = new[] { _format, _level, _split };
            for (int i = 0; i < 3; i++)
            {
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i == 0 ? 42 : 29));
                panel.Controls.Add(new Label { AutoSize = true, Text = captions[i], Anchor = AnchorStyles.Left, ForeColor = Dark.Muted }, i * 2, 0);
                boxes[i].Anchor = AnchorStyles.Left | AnchorStyles.Right;
                boxes[i].AccessibleName = captions[i];
                panel.Controls.Add(boxes[i], i * 2 + 1, 0);
            }
            var target = Dark.Row(4);
            target.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 100);
            target.Controls.Add(_destination, 0, 0);
            var browse = new WbButton();
            Setup(browse, T("저장 위치와 이름..."), ChooseOutput);
            Setup(_estimate, T("용량 계산"), Estimate);
            _checkFiles.Margin = new Padding(px(8), 0, px(8), 0);
            _checkFiles.Checked = DriverService.CheckChanged;
            _checkFiles.CheckedChanged += delegate   // saved at once, as the theme is
            {
                DriverService.CheckChanged = _checkFiles.Checked;
                try { DriverService.SaveSettings(DriverService.SettingsFile); }
                catch (Exception ex) { Notice(T("설정을 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message); }
            };
            _tips.SetToolTip(_checkFiles, T("팩을 만들 때 파일이 서명한 뒤 바뀐 드라이버를 찾아 알려 줍니다. drvsetup /auto는 이런 드라이버를 설치하지 않습니다."));
            target.Controls.Add(_checkFiles, 1, 0);
            target.Controls.Add(browse, 2, 0);
            target.Controls.Add(_estimate, 3, 0);
            panel.Controls.Add(target, 0, 1);
            panel.SetColumnSpan(target, 6);
            Wb.Edges(panel, AnchorStyles.Bottom);
            _level.SelectedIndexChanged += delegate
            {
                if (_syncingOutput || _level.SelectedIndex < 0) return;
                if (FormatExt() == ".7z") _7zLevel = _level.SelectedIndex;
                if (FormatExt() == ".wim") _wimLevel = _level.SelectedIndex;
                UpdateFormatButton();
            };
            SyncLevels();
            return panel;
        }

        void SyncLevels()
        {
            _syncingOutput = true;
            _level.Items.Clear();
            string ext = FormatExt();
            _level.Enabled = ext != ".zip";
            _level.Items.AddRange(ext == ".7z" ? SevenZipLevels : ext == ".wim" ? WimLevels : new[] { T("기본값") });
            _level.SelectedIndex = ext == ".7z" ? _7zLevel : ext == ".wim" ? _wimLevel : 0;
            _syncingOutput = false;
        }

        // Only a pack's extension is replaced: "pack v1.2" is a name, not a ".2" file.
        static string WithExt(string file, string ext)
        {
            bool pack = new[] { ".7z", ".zip", ".wim" }.Contains(Path.GetExtension(file).ToLowerInvariant());
            return (pack ? file.Substring(0, file.Length - Path.GetExtension(file).Length) : file) + ext;
        }

        string OutputFile()
        {
            if (_target != null) return WithExt(_target, FormatExt());
            if (_made != null) return Path.Combine(Path.GetDirectoryName(_made.File), _made.Name + FormatExt());
            return Path.Combine(DriverService.MyPackFolder, "drivers" + FormatExt());
        }

        void ChooseOutput()
        {
            string file = OutputFile(), ext = FormatExt();
            using (var dlg = new SaveFileDialog
            {
                Title = _split.SelectedIndex == 0 ? T("만들 드라이버팩") : T("만들 드라이버팩 (이름 뒤에 _<장치 종류/팩 이름>이 붙습니다)"),
                Filter = string.Format(T("드라이버 팩 (*{0})|*{0}"), ext), OverwritePrompt = false,
                FileName = Path.GetFileName(file), InitialDirectory = Path.GetDirectoryName(file)
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _target = WithExt(dlg.FileName, ext);
            }
            _search.Clear();
            _navClass = null;
            FillPlan();
        }

        void ReviewPack()
        {
            if (_rows.Count == 0) { Notice(T("먼저 드라이버 목록을 읽으세요.")); return; }
            _search.Clear();
            SetView(false, true);
        }

        async void Estimate()
        {
            var picked = Ticked();
            if (picked.Count == 0) { Notice(T("드라이버를 하나 이상 체크하세요.")); return; }
            var jobs = Jobs(OutputFile(), picked, _split.SelectedIndex, _loadedSource);
            string src = _loadedSource;
            SetBusy(true, T("용량 계산 중..."));
            string result;
            bool failed = false;
            try
            {
                var sizes = await Task.Run(() => DriverService.UnpackedSizes(src, jobs));
                failed = sizes.Values.Any(n => n <= 0);
                result = failed ? T("일부 파일의 용량을 확인할 수 없습니다.") : string.Format(T("압축 전 예상 용량 {0}"), SizeText(sizes.Values.Sum()));
            }
            catch (Exception e) { failed = true; result = e.Message; }
            if (IsDisposed) return;
            SetBusy(false, "");
            Notice(result, failed);
        }
    }
}
