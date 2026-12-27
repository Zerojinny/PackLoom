using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    // 만든 팩 열기: go on from a pack made before. Its drivers are ticked in the open source (PC lists picked again, the rest
    // by hardware ID), the table shows each one's version in the pack beside the one it would get now, and a split set
    // also shows which of its packs would be made again (만들 팩).
    sealed partial class PackForm
    {
        // An INF ticked by hand in the pack, and the source rows that take its place.
        sealed class HandRow { public PackUpdate Update; public int[] Rows; public bool Newer; }

        sealed class MadePack
        {
            public string File, Name;      // the pack opened; the name to save under (a split set's own, no extension)
            public int Split;
            public List<PackManifest> Set; // the pack, or the whole split set
            public List<InfRecord> Records;
            public List<HandRow> Hand;
            public HashSet<string> Holds;  // InfKey of each INF in it
            public readonly Dictionary<string, InfCandidate> Has = new Dictionary<string, InfCandidate>();   // PC device (PickKey) -> its driver in the pack, null = none
        }

        enum PackState { Newer, Added, Older, Part, Gone, None, Same }   // the table's order
        static readonly string[] StateNames = { T("새 버전"), T("새로 더함"), T("이전 버전"), T("일부 없음"), T("소스에 없음"), T("없음"), T("그대로") };

        sealed class PlanRow { public string File, Classes, Do; public int Newer; }
        static readonly string DoMake = T("만들기"), DoSkip = T("건너뜀"), DoGone = T("빠짐");

        const int LogRow = 3;       // the log's row in the window's table
        // shortcut: a made pack's table shows this many rows; narrow by class, state or search. Virtual, as the INF list, if that is not enough.
        const int MadeRowsShown = 3000;

        MadePack _made;
        string _pendingMade;        // a pack to open once the source is read
        PackState? _state;          // the state chip picked
        int _madeHidden;            // rows past MadeRowsShown
        bool _planView;
        List<PlanRow> _planRows = new List<PlanRow>();
        // The device table's looks, changed in place when a pack opens: provider and PC count make room for versions and state.
        readonly int[] _deviceMono = { 1, 3, 3 }, _deviceDim = { 2, 4 };
        readonly float[] _deviceShares = { .36f, .22f, .16f, .16f, .10f };

        readonly TableLayoutPanel _strip = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = new Padding(0), Visible = false };
        readonly Label _stripName = new Label { AutoSize = true }, _stripMore = new Label { AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Dark.Text2 };
        readonly WbButton _closeMade = new WbButton(), _showPlan = new WbButton(WbButton.Look.Segment), _repick = new WbButton { Arrow = true, Visible = false };
        readonly ContextMenuStrip _repickMenu = new ContextMenuStrip();
        readonly FlowLayoutPanel _stateBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0), Visible = false };
        readonly ListView _plan = new ListView();
        readonly TableLayoutPanel _planPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
        readonly Label _changeCap = new Label { ForeColor = Dark.Muted }, _inChange = new Label(), _saveCap = new Label { ForeColor = Dark.Muted }, _inSave = new Label();
        Label _navCaption;

        // An INF by name and version, wherever it lies: to know whether the pack already holds a source INF.
        static string InfKey(string path, string driverVer) { return (FileName(path) + "|" + driverVer).ToLowerInvariant(); }

        // ---- the parts ----

        Control MakeStrip(Func<int, int> px)
        {
            Setup(_closeMade, T("닫기"), () => { CloseMade(); Notice(T("팩을 닫았습니다. 체크는 그대로입니다."), false); });
            _tips.SetToolTip(_closeMade, T("이 팩과 견주기를 그만둡니다. 체크는 그대로 둡니다."));
            _stripName.Font = Wb.Ui(this, 14, FontStyle.Bold);
            var caption = new Label { Text = T("이어서 하는 팩"), AutoSize = true, ForeColor = Dark.Muted, Font = Wb.Ui(this, 12) };
            _strip.Padding = new Padding(px(16), px(8), px(16), px(8));
            var items = new Control[] { caption, _stripName, _stripMore, _closeMade };
            for (int i = 0; i < items.Length; i++)
            {
                _strip.ColumnStyles.Add(new ColumnStyle(i == 2 ? SizeType.Percent : SizeType.AutoSize, 100));
                if (i != 2) items[i].Anchor = AnchorStyles.Left;
                items[i].Margin = new Padding(0, 0, i == 3 ? 0 : px(10), 0);
                _strip.Controls.Add(items[i], i, 0);
            }
            Wb.Edges(_strip, AnchorStyles.Bottom);
            Dark.AddMenu(_repickMenu, T("이 PC에 맞는 것"), () => PickForPcs(ThisPc, afresh: true));
            Dark.AddMenu(_repickMenu, T("PC 목록 파일..."), () => PickForPcs(null, afresh: true));
            _repick.Text = T("체크를 비우고 PC로 고르기");
            _repick.Margin = new Padding(0, px(8), 0, 0);
            Dark.MenuButton(_repick, _repickMenu);
            return _strip;
        }

        // 전체 and one button per state, those with nothing hidden.
        Control MakeStateBar(Func<int, int> px)
        {
            _stateBar.Padding = new Padding(px(12), px(6), px(12), px(6));
            for (int i = -1; i < StateNames.Length; i++)
            {
                PackState? state = i < 0 ? (PackState?)null : (PackState)i;
                var b = new WbButton(WbButton.Look.Segment) { Margin = new Padding(0, 0, px(4), 0) };
                Setup(b, "", () => { _state = state; FillDevices(); });
                _stateBar.Controls.Add(b);
            }
            Wb.Edges(_stateBar, AnchorStyles.Bottom);
            return _stateBar;
        }

        void MakePlanTable()
        {
            _plan.Dock = DockStyle.Fill;
            _plan.View = View.Details;
            _plan.FullRowSelect = true;
            _plan.HideSelection = false;
            _plan.MultiSelect = false;
            Wb.Table(_plan, new int[0], new[] { 1, 3 }, new[] { .29f, .21f, .13f, .16f, .21f },
                     (item, col) => col != 4 ? null : Pill(((PlanRow)item.Tag).Do == DoMake ? PackState.Newer : ((PlanRow)item.Tag).Do == DoSkip ? PackState.Same : PackState.Gone));
            foreach (var c in new[] { T("팩"), T("장치 종류"), T("새로 담을 INF"), T("지금 크기"), T("할 일") }) _plan.Columns.Add(c, 100);
            _planPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _planPanel.Controls.Add(_plan, 0, 0);
        }

        static Color[] Pill(PackState s)
        {
            return s == PackState.Newer || s == PackState.Added ? new[] { Dark.ChipBack, Dark.ChipText }
                 : s == PackState.Same ? new[] { Dark.NavOn, Dark.Text2 } : new[] { Dark.WarnBack, Dark.WarnText };
        }

        // ---- opening and closing ----

        async void OpenMade() { await OpenMadeAsync(null); }

        // file null: ask for it. loaded: the source was read for this pack just now.
        async Task OpenMadeAsync(string file, bool loaded = false)
        {
            if (file == null)
                using (var dlg = new OpenFileDialog { Title = T("이어서 할 팩"), Filter = T("드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim"),
                                                      InitialDirectory = Directory.Exists(DriverService.MyPackFolder) ? DriverService.MyPackFolder : "" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    file = dlg.FileName;
                    DriverService.RememberMyPackFolder(Path.GetDirectoryName(file));
                }
            string failed = null;
            var lines = new List<string>();
            List<PackManifest> set = null;   // null: no record
            SetBusy(true, T("팩의 기록 읽는 중..."));
            try
            {
                set = await Task.Run(() =>
                {
                    var m = DriverService.ReadManifest(file);
                    if (m == null || m.Split == 0) return m == null ? null : new List<PackManifest> { m };
                    var all = DriverService.ListMyPacks(Path.GetDirectoryName(file), lines);
                    return DriverService.SetOf(all.FirstOrDefault(p => SameFile(p.File, file)) ?? m, all);
                });
            }
            catch (Exception ex) { failed = ex.Message; }
            SetBusy(false, "");
            foreach (var l in lines) Log(T("건너뜀(읽을 수 없음): ") + l);
            if (failed != null) { Notice(T("팩을 열지 못했습니다: ") + failed); return; }

            // The open source, else the one the pack was made from, else the last one. The pack itself is no source to compare with.
            if (_rows.Count == 0 || SameFile(_loadedSource, file))
            {
                var from = set == null ? null : set.Select(p => p.Source).FirstOrDefault(DriverService.SourceExists);
                if (from == null && DriverService.SourceExists(Src()) && !SameFile(Src(), file)) from = Src();
                if (loaded || from == null || SameFile(from, file))
                {
                    if (!loaded) _pendingMade = file;
                    Notice(loaded ? T("이 소스에 .inf가 없습니다") : T("팩을 만든 소스가 없습니다. 왼쪽 위 '소스'에서 견줄 소스를 고르면 이 팩을 이어서 엽니다."));
                    return;
                }
                _source = from;
                _pendingMade = file;
                LoadList();
                return;
            }
            if (set == null && Directory.Exists(_loadedSource)
                && Path.GetFullPath(file).StartsWith(Path.GetFullPath(_loadedSource).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            {
                Notice(T("소스 안에 있는 원본 팩입니다. PackLoom으로 만든 팩을 고르세요."));
                return;
            }
            int now = _ticked.Count(t => t);
            if (now > 0 && Dark.Message(this, string.Format(T("지금 체크한 INF {0}개를 '{1}'의 내용으로 바꿉니다."), now, Path.GetFileName(file)),
                                        Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

            SetBusy(true, T("팩을 소스와 견주는 중..."));
            bool noRecord = set == null;
            var recs = new List<InfRecord>();
            List<PackUpdate> hand = null;
            string[] pcFiles = null;
            var known = _rows.Select(r => r.Record).ToList();
            lines.Clear();
            var files = noRecord ? new List<string> { file } : set.Select(p => p.File).ToList();
            var progress = new DriverService.PackProgress { Step = T("팩의 INF 읽는 중") };
            progress.Start(files.Count, files.Count);
            using (new ProgressWindow(this, progress, Text, ShowLog))
                try
                {
                    await Task.Run(() =>
                    {
                        foreach (var f in files)
                        {
                            progress.Begin(Path.GetFileName(f));
                            recs.AddRange(DriverService.ListRecords(f, lines));
                            progress.End(Path.GetFileName(f), 1, true);
                        }
                        if (recs.Count == 0) throw new InvalidDataException(T("팩에 INF가 없습니다"));
                        if (noRecord) set = new List<PackManifest> { DriverService.ManifestOf(file, recs) };
                        // A split set as one pack: the source is gone through once.
                        var whole = new PackManifest { File = file };
                        foreach (var p in set) whole.Infs.AddRange(p.Infs.Where(e => p.PcLists == 0 || !e.FromPcs));
                        hand = whole.Infs.Count == 0 ? new List<PackUpdate>() : DriverService.CheckPack(whole, _loadedSource, lines.Add, known, recs);
                        var withPcs = set.FirstOrDefault(p => p.PcLists > 0);
                        if (withPcs == null) return;
                        pcFiles = DriverService.ExtractPcLists(withPcs.File);
                        // Opened with some of its lists only, it would be made again without the other PCs' drivers.
                        int read = DriverService.LoadDeviceLists(pcFiles, lines.Add).Count;
                        if (read < withPcs.PcLists) throw new InvalidDataException(string.Format(T("팩에 든 PC 목록 {0}개 중 {1}개만 읽을 수 있습니다. 이대로 다시 만들면 나머지 PC의 드라이버가 빠지므로 열지 않았습니다."), withPcs.PcLists, read));
                    });
                }
                catch (Exception ex) { failed = ex.Message; }
            SetBusy(false, "");
            foreach (var l in lines) Log("  " + l);
            if (failed != null) { Notice(T("팩을 소스와 견주지 못했습니다: ") + failed); return; }

            _made = null;
            if (_pcs.Count > 0) ClearPcDevices();   // an earlier pick's lists would go into this pack
            Array.Clear(_ticked, 0, _ticked.Length);
            _pcTicked.Clear();
            _kept = false;
            var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _rows.Count; i++) at[_rows[i].Record.Path] = i;
            var first = set.FirstOrDefault(p => SameFile(p.File, file)) ?? set[0];
            string ext = Path.GetExtension(file).ToLowerInvariant();
            _format.SelectedIndex = Math.Max(0, _format.Items.Cast<string>().ToList().FindIndex(x => x.StartsWith(ext + " ", StringComparison.Ordinal)));
            _split.SelectedIndex = first.Split;
            _made = new MadePack
            {
                File = file, Name = first.Split > 0 ? first.Set : Path.GetFileNameWithoutExtension(file), Split = first.Split, Set = set, Records = recs,
                Hand = hand.Select(u => new HandRow { Update = u, Rows = u.Paths.Select(p => at[p]).ToArray() }).ToList(),
            };
            _made.Holds = new HashSet<string>(set.SelectMany(p => p.Infs).Select(e => InfKey(e.PackPath, e.DriverVer)));
            foreach (var h in _made.Hand)
            {
                // Kept itself, with the newer INFs for some of its IDs in the pack already: nothing changes.
                var keys = h.Rows.Select(i => InfKey(_rows[i].Record.Path, _rows[i].DriverVer)).ToList();
                h.Newer = h.Update.Newer && !(keys.All(_made.Holds.Contains) && keys.Contains(InfKey(h.Update.Entry.PackPath, h.Update.Entry.DriverVer)));
                foreach (int i in h.Rows) _ticked[i] = true;
            }
            _state = null;
            var pcPack = set.FirstOrDefault(p => p.PcLists > 0);
            string how = first.Split == 0 ? string.Format(T("{0:yyyy-MM-dd}에 만듦"), first.Created) : string.Format(T("한 벌 {0}개 · {1}"), set.Count, SplitNames[first.Split]);
            if (noRecord) how += " · " + T("기록이 없어 모두 직접 고른 것으로 봅니다");
            else how += " · " + (pcPack == null ? T("PC 목록 없음") : string.Format(T("PC 목록 {0}개"), pcPack.PcLists) + " · " + ModeShort[(int)pcPack.PickMode]);
            if (_made.Hand.Count > 0) how += " · " + string.Format(T("직접 고른 INF {0:N0}개"), _made.Hand.Count);
            _stripName.Text = _made.Name + (first.Split > 0 ? "" : ext);
            _stripMore.Text = how;
            ShowMade();
            UpdatePcSummary();
            if (pcFiles != null)
            {
                SetMode(pcPack.PickMode);
                await PickAsync(pcFiles);
                if (_made == null || _pcs.Count == 0) return;   // it told why
            }
            SetView(true, first.Split > 0);
            UpdateStatus();
            var states = DeviceRows().GroupBy(StateOf).OrderBy(g => g.Key).ToList();
            int gone = states.Where(g => g.Key == PackState.Gone).Sum(g => g.Count());
            string found = string.Join(" · ", states.Select(g => StateNames[(int)g.Key] + " " + g.Count().ToString("N0")));
            if (gone > 0) Notice(found + T(". 소스에 없는 것은 새 팩에서 빠집니다."));
            else if (_planView) Log(found);
            else Notice(found, false);
        }

        static bool SameFile(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        void CloseMade()
        {
            _made = null;
            ShowMade();
            UpdatePcSummary();
            SetView(_picks.Count > 0);
        }

        // The strip and the device table's columns, with a pack open or not.
        void ShowMade()
        {
            bool on = _made != null;
            _target = null;
            _changeIndex = -1;
            _strip.Visible = on;
            _showPlan.Visible = PlanOn();
            var names = on ? new[] { T("팩에 든 버전"), T("이번에 담을 버전"), T("상태") } : new[] { T("제공자"), T("버전"), "PC" };
            for (int i = 0; i < 3; i++) _devices.Columns[i + 2].Text = names[i];
            (on ? new[] { .31f, .18f, .15f, .16f, .20f } : new[] { .36f, .22f, .16f, .16f, .10f }).CopyTo(_deviceShares, 0);
            _deviceMono[2] = on ? 2 : 3;
            Wb.Fit(_devices);
        }

        // The driver each of these PC devices has in the open pack, picked the same way.
        async Task FindInPack(List<PcDevices> pcs, PickMode mode)
        {
            var made = _made;
            var old = new List<DevicePick>();
            await Task.Run(() => DriverService.PickForPcs(made.Records, pcs, mode, x => { }, old));
            foreach (var p in old) made.Has[PickKey(p)] = p.Chosen < 0 ? null : p.Candidates[p.Chosen].Inf;
        }

        // ---- the table: PC devices, then the INFs ticked by hand ----

        IEnumerable<object> DeviceRows() { return _made == null ? _picks : _picks.Concat<object>(_made.Hand); }

        // The source rows a device or a pack's INF ticks.
        int[] TickRows(object row)
        {
            var p = row as DevicePick;
            return p == null ? ((HandRow)row).Rows : p.Chosen < 0 ? new int[0] : new[] { p.Candidates[p.Chosen].Row };
        }

        InfCandidate InPack(DevicePick p)
        {
            InfCandidate has;
            return _made.Has.TryGetValue(PickKey(p), out has) ? has : null;
        }

        PackState StateOf(object row)
        {
            var h = row as HandRow;
            if (h != null) return h.Rows.Length == 0 ? PackState.Gone : h.Update.Missing ? PackState.Part : h.Newer ? PackState.Newer : PackState.Same;
            var p = (DevicePick)row;
            var has = InPack(p);
            if (p.Chosen < 0) return has == null ? PackState.None : PackState.Gone;
            if (has == null) return PackState.Added;
            var now = p.Candidates[p.Chosen].Inf;
            int c = now.Date != has.Date ? now.Date.CompareTo(has.Date) : now.Version.CompareTo(has.Version);
            return c > 0 ? PackState.Newer : c < 0 ? PackState.Older : PackState.Same;
        }

        // { device, INF, version in the pack, version now }
        string[] TextsOf(object row)
        {
            var h = row as HandRow;
            if (h != null)
            {
                var u = h.Update;
                string old = Version(u.Entry.DriverVer);
                return new[] { u.Entry.Device.Length > 0 ? u.Entry.Device : FileName(u.Entry.PackPath), FileName(h.Rows.Length > 0 ? u.Paths[0] : u.Entry.PackPath),
                               old, h.Rows.Length == 0 ? "-" : h.Newer ? Version(u.NewVer) : old };
            }
            var p = (DevicePick)row;
            var has = InPack(p);
            var now = p.Chosen < 0 ? null : p.Candidates[p.Chosen].Inf;
            return new[] { (p.Device.Name ?? p.Device.HardwareIds.FirstOrDefault()) + (_changed.Contains(p) ? Wb.BadgeSep + T("직접 바꿈") : ""),
                           now != null ? FileName(now.Path) : has != null ? FileName(has.Path) : p.Candidates.Count > 0 ? T("자동으로 고르지 않음") : T("드라이버 없음"),
                           has == null ? "-" : has.Version.ToString(), now == null ? "-" : now.Version.ToString() };
        }

        void FillMade(string q, object keep)
        {
            var rows = DeviceRows().Where(r => _navClass == null || string.Equals(PickClass(r), _navClass, StringComparison.CurrentCultureIgnoreCase))
                .Select(r => new { Row = r, State = StateOf(r), Texts = TextsOf(r) })
                .Where(r => q.Length == 0 || Found(r.Texts[0], q) || Found(r.Texts[1], q) || (r.Row is DevicePick && ((DevicePick)r.Row).Device.HardwareIds.Any(id => Found(id, q)))).ToList();
            var counts = rows.GroupBy(r => r.State).ToDictionary(g => g.Key, g => g.Count());
            if (_state != null && !counts.ContainsKey(_state.Value)) _state = null;
            for (int i = -1; i < StateNames.Length; i++)
            {
                var b = (WbButton)_stateBar.Controls[i + 1];
                int n = rows.Count;
                if (i >= 0) counts.TryGetValue((PackState)i, out n);
                b.Text = (i < 0 ? T("전체") : StateNames[i]) + " " + n.ToString("N0");
                b.Visible = i < 0 || n > 0;
                b.Set(i < 0 ? _state == null : _state == (PackState)i);
            }
            var shown = rows.Where(r => _state == null || r.State == _state).OrderBy(r => r.State).ThenBy(r => r.Texts[0], StringComparer.CurrentCultureIgnoreCase).ToList();
            _madeHidden = Math.Max(0, shown.Count - MadeRowsShown);
            _devices.Items.AddRange(shown.Take(MadeRowsShown).Select(r =>
            {
                var item = new ListViewItem(r.Texts.Concat(new[] { StateNames[(int)r.State] }).ToArray()) { Tag = r.Row, Checked = TickRows(r.Row).Any(i => _ticked[i]) };
                if (r.State == PackState.Gone || r.State == PackState.None) item.ForeColor = Dark.Bad;
                return item;
            }).ToArray());
            foreach (ListViewItem item in _devices.Items) if (item.Tag == keep) { item.Selected = true; break; }
        }

        // The right panel with a pack open: what changes, why, how it is saved.
        void ShowMadeInspector(DevicePick p, ref string why, ref string stats, ref InfSummary r)
        {
            var row = _devices.SelectedItems.Count == 1 ? _devices.SelectedItems[0].Tag : null;
            var h = row as HandRow;
            Line(_saveCap, T("저장"));
            string save = T("이름을 따로 정하지 않으면 원래 이름으로 만듭니다. 새 팩이 다 만들어진 뒤에 바꾸므로, 실패해도 원래 팩은 남습니다.");
            if (_planView)
            {
                Line(_inKind, T("만들 팩"));
                Line(_inTitle, Path.GetFileNameWithoutExtension(OutputFile()));
                Line(_inSub, _formatBtn.Text);
                int make = _planRows.Count(x => x.Do == DoMake), skip = _planRows.Count(x => x.Do == DoSkip), gone = _planRows.Count(x => x.Do == DoGone);
                Line(_changeCap, T("시간"));
                Line(_inChange, PcsForPack() != null ? T("PC 목록으로 고른 팩은 건너뛰지 않고 모두 다시 만듭니다.")
                              : make == 0 ? T("팩의 내용이 지금 소스와 같아, 다시 만들 팩이 없습니다.")
                              : skip == 0 ? T("모두 다시 만듭니다. 내용이 같은 팩은 SDIO 원본 팩(DP_이름_번호)에서 고른 것만 건너뜁니다.")
                              : string.Format(T("바뀐 팩 {0}개만 만들고, 내용이 같은 {1}개는 그대로 둡니다."), make, skip));
                Line(_whyCap, T("용량"));
                why = _made.Hand.Count > 0 ? T("직접 고른 INF는 하드웨어 ID마다 가장 새 INF로 바꾸므로, 여러 INF로 나뉘면 팩이 커질 수 있습니다. PC로 고르면 장치마다 필요한 것만 담습니다.")
                                           : T("PC 목록의 장치에 필요한 드라이버만 담습니다.");
                _repick.Visible = _made.Hand.Count > 0;
                stats = "";
                if (_target != null) save = OutputFile();
                if (gone > 0) save += " " + string.Format(T("이번에 만들지 않는 예전 팩 {0}개는 다 만든 뒤 지울지 묻습니다."), gone);
            }
            else if (h != null || p != null)
            {
                if (h != null)
                {
                    Line(_inKind, T("선택한 INF"));
                    Line(_inTitle, TextsOf(h)[0]);
                    Line(_inSub, FileName(h.Update.Entry.PackPath));
                    Line(_whyCap, T("고른 이유"));
                    why = T("팩을 만들 때 직접 고른 INF입니다. 같은 하드웨어 ID를 지원하는 가장 새 INF로 바꿉니다.");
                    stats = h.Update.Status;
                    if (h.Rows.Length > 0) r = _rows[h.Rows[0]];
                }
                var t = TextsOf(h != null ? (object)h : p);
                Line(_changeCap, T("바뀌는 것"));
                switch (StateOf(h != null ? (object)h : p))
                {
                    case PackState.Newer: Line(_inChange, string.Format(T("{0}에서 {1}로 올라갑니다."), t[2], t[3])); break;
                    case PackState.Older: Line(_inChange, string.Format(T("{0}에서 {1}로 내려갑니다. 소스에 팩보다 새 드라이버가 없습니다."), t[2], t[3])); break;
                    case PackState.Added: Line(_inChange, string.Format(T("팩에 없던 드라이버입니다. {0}을 새로 담습니다."), t[3])); break;
                    case PackState.Part: Line(_inChange, T("이 INF가 지원하던 장치 일부가 소스에 없어, 그 장치는 새 팩에서 빠집니다.")); break;
                    case PackState.Gone: Line(_inChange, T("이 소스에 없어 새 팩에서 빠집니다. 남기려면 이 드라이버가 있는 소스를 쓰세요.")); break;
                    case PackState.None: Line(_inChange, T("팩에도 소스에도 담을 드라이버가 없습니다.")); break;
                    default: Line(_inChange, T("팩에 든 것과 버전이 같습니다.")); break;
                }
            }
            Line(_inSave, save);
        }

        // ---- 만들 팩: a split set's packs, and which of them would be made again ----

        bool PlanOn() { return _rows.Count > 0; }

        void SplitChanged()
        {
            _showPlan.Visible = PlanOn();
            if (_planView && !PlanOn()) SetView(true); else UpdateStatus();
        }

        // Whether Make would leave this pack of the opened set as it is.
        bool Skips(string file, string src, List<string> infs, IDictionary<string, InfSummary> info, PackPcs pcs, int mode, string name, int level)
        {
            var old = _made == null ? null : _made.Set.FirstOrDefault(p => SameFile(p.File, file));
            return old != null && old.Text != null && File.Exists(file) && DriverService.WouldSkip(old, src, infs, info, pcs, mode, mode == 0 ? null : name, level);
        }

        void MakePlan()
        {
            var picked = Ticked();
            var info = InfoOf(picked);
            var pcs = PcsForPack();
            int mode = _split.SelectedIndex, level = PackLevel();
            string file = OutputFile();
            string name = Path.GetFileNameWithoutExtension(file);
            bool original = _made != null && _made.Split > 0 && mode > 0 && SameFile(Path.Combine(Path.GetDirectoryName(_made.File), _made.Name), Path.Combine(Path.GetDirectoryName(file), name));
            var jobs = picked.Count == 0 ? new Dictionary<string,List<string>>() : Jobs(file, picked, mode, _loadedSource);
            _destination.Text = (_made == null && _target == null ? T("저장 위치를 선택하세요.") + "  " : "") + file;
            _tips.SetToolTip(_destination, _destination.Text);
            _planRows = jobs.Select(j => new PlanRow
            {
                File = j.Key, Newer = _made == null ? j.Value.Count : j.Value.Count(p => !_made.Holds.Contains(InfKey(p, info[p].DriverVer))), Classes = Few(j.Value.Select(p => info[p].Class)),
                Do = Skips(j.Key, _loadedSource, j.Value, info, pcs, mode, name, level) ? DoSkip : DoMake,
            }).Concat((original ? _made.Set.AsEnumerable() : Enumerable.Empty<PackManifest>()).Where(p => !jobs.ContainsKey(p.File) && File.Exists(p.File)).Select(p => new PlanRow { File = p.File, Classes = Few(p.Infs.Select(e => e.Class)), Do = DoGone }))
              .OrderBy(r => r.Do == DoSkip).ThenBy(r => r.Do == DoGone).ThenBy(r => r.File, StringComparer.CurrentCultureIgnoreCase).ToList();
            _showPlan.Text = string.Format(T("만들 팩 ({0})"), jobs.Count);
        }

        // The most common names, two at most.
        static string Few(IEnumerable<string> names)
        {
            var l = names.Where(n => n.Length > 0).GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            return string.Join(", ", l.Take(2)) + (l.Count > 2 ? string.Format(T(" 외 {0}종"), l.Count - 2) : "");
        }

        // The view's button keeps its count while another view is up; after the event that changed the ticks.
        void QueuePlan()
        {
            // Compute the full destination list only while reviewing, not on each virtual-list tick.
            if (!PlanOn()) return;
            _showPlan.Text = T("만들 팩");
        }

        IEnumerable<NavItem> PlanNav()
        {
            yield return new NavItem { Text = T("전체"), Count = _planRows.Count.ToString() };
            foreach (var what in new[] { DoMake, DoSkip, DoGone })
            {
                int n = _planRows.Count(r => r.Do == what);
                if (n > 0 || what != DoGone) yield return new NavItem { Key = what, Text = what, Count = n.ToString(), Warn = what == DoGone };
            }
        }

        void FillPlan()
        {
            MakePlan();
            if (_navClass != null && !_planRows.Any(r => r.Do == _navClass)) _navClass = null;
            string q = _search.Text.Trim();
            _plan.BeginUpdate();
            _plan.Items.Clear();
            foreach (var r in _planRows.Where(r => (_navClass == null || r.Do == _navClass) && (q.Length == 0 || Found(Path.GetFileName(r.File), q) || Found(r.Classes, q))))
            {
                string name = Path.GetFileName(r.File);
                var file = new FileInfo(r.File);
                _plan.Items.Add(new ListViewItem(new[]
                {
                    name, r.Classes,
                    r.Newer > 0 ? r.Newer.ToString("N0") : "-", file.Exists ? SizeText(file.Length) : "-", r.Do,
                }) { Tag = r });
            }
            _plan.EndUpdate();
            Wb.Fit(_plan);
            _title.Text = _navClass ?? T("전체");
            _status.Text = "";
            int make = _planRows.Count(r => r.Do == DoMake), skip = _planRows.Count(r => r.Do == DoSkip), gone = _planRows.Count(r => r.Do == DoGone);
            _summary.Text = string.Format(T("팩 {0}개 만들기 · {1}개 건너뜀"), make, skip) + (gone > 0 ? string.Format(T(" · {0}개 빠짐"), gone) : "");
            _dot.Failed = gone > 0;
            RefreshNav();
            ShowInspector(null, -1);
        }

        static string SizeText(long bytes)
        {
            double mb = bytes / 1048576.0;
            return mb >= 1024 ? (mb / 1024).ToString("0.0") + " GB" : mb >= 10 ? mb.ToString("N0") + " MB" : Math.Max(.1, mb).ToString("0.0") + " MB";
        }
    }
}
