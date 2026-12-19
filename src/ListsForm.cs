using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    // Saved device lists (.drvlist) in a folder: see their devices, delete, merge, or pick a pack's drivers with them.
    // Layout (UI design F): top = folder; left = the list files; center = the selected lists'
    // devices; right = the selected list's details and the log; bottom = the actions.
    sealed class ListsForm : Form
    {
        readonly TextBox _folder = new TextBox();
        readonly ListView _files = new ListView();
        readonly DeviceTree _devices;
        readonly Button _browse = new Button(), _refresh = new Button(), _delete = new Button(), _rename = new Button(), _merge = new Button(), _share = new Button(), _pick = new Button();
        readonly Label _title = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) };
        readonly Label _count = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted, Margin = new Padding(3, 8, 3, 3) };
        readonly Label _inName = new Label { AutoSize = true }, _inSub = new Label { AutoSize = true, ForeColor = Dark.Muted },
                       _inStats = new Label { AutoSize = true }, _inPath = new Label { AutoSize = true, Font = new Font("Consolas", 9f), ForeColor = Dark.Muted };
        readonly Label _summary = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted };
        readonly TextBox _log = new TextBox();
        readonly Func<PackForm> _openPack;
        Dictionary<string, PcDevices> _loaded = new Dictionary<string, PcDevices>(StringComparer.OrdinalIgnoreCase);

        public ListsForm(Func<PackForm> openPack)
        {
            _openPack = openPack;
            Text = Lang.T("PackLoom - 저장한 장치 목록 관리");
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(1200 * k), (int)(720 * k));
            MinimumSize = new Size((int)(860 * k), (int)(480 * k));
            StartPosition = FormStartPosition.CenterParent;

            var top = Dark.Row(5);
            top.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100);
            top.Controls.Add(Dark.Heading(this, Lang.T("장치 목록"), 1), 0, 0);
            top.Controls.Add(new Label { Text = Lang.T("폴더"), AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted }, 1, 0);
            _folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _folder.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Reload(); } };
            top.Controls.Add(_folder, 2, 0);
            Setup(_browse, Lang.T("폴더..."), () =>
            {
                var picked = Dark.PickFolder(this, string.Format(Lang.T("PC 장치 목록(*{0}) 폴더"), DriverService.DeviceListExt), _folder.Text);
                if (picked != null) { _folder.Text = picked; Reload(); }
            });
            Setup(_refresh, Lang.T("새로 고침"), Reload);
            top.Controls.Add(_browse, 3, 0);
            top.Controls.Add(_refresh, 4, 0);

            // Left: the list files.
            Columns(_files, k, Lang.T("파일"), 180, Lang.T("장치"), 60, "PC", 120);
            _files.MultiSelect = true;
            Dark.DrawHeader(_files);
            _files.LabelEdit = true;
            _files.AfterLabelEdit += (s, e) => { e.CancelEdit = true; if (e.Label != null) Rename(_files.Items[e.Item], e.Label); };
            _files.SelectedIndexChanged += delegate { ShowDevices(); };
            _files.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete) Delete();
                else if (e.KeyCode == Keys.F2) StartRename();
                else if (e.KeyCode == Keys.A && e.Control) foreach (ListViewItem i in _files.Items) i.Selected = true;
            };
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(8 * k)) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(Dark.Caption(Lang.T("목록 파일 (여럿 고르기: Ctrl, Shift)")), 0, 0);
            left.Controls.Add(_files, 0, 1);

            // Center: the selected lists' devices.
            _devices = new DeviceTree(k);
            _title.Font = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0), Padding = new Padding(4) };
            bar.Controls.AddRange(new Control[] { _title, _count });
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding((int)(6 * k), 0, (int)(6 * k), (int)(6 * k)) };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            center.Controls.Add(bar, 0, 0);
            center.Controls.Add(_devices, 0, 1);

            // Right: the selected list, then the log.
            _inName.Font = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold);
            int wide = (int)(300 * k);
            foreach (var l in new[] { _inName, _inSub, _inStats, _inPath }) { l.MaximumSize = new Size(wide, 0); l.Margin = new Padding(3, 2, 3, 4); }
            _log.Multiline = true; _log.ReadOnly = true; _log.ScrollBars = ScrollBars.Vertical;
            _log.Dock = DockStyle.Fill;
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(10 * k)) };
            foreach (var c in new Control[] { Dark.Caption(Lang.T("선택한 목록")), _inName, _inSub, _inStats, Dark.Caption(Lang.T("파일 위치")), _inPath, Dark.Caption(Lang.T("로그")) })
            {
                right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                right.Controls.Add(c, 0, right.RowStyles.Count - 1);
            }
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.Controls.Add(_log, 0, right.RowStyles.Count - 1);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 400 * k));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330 * k));
            body.Controls.Add(left, 0, 0);
            body.Controls.Add(center, 1, 0);
            body.Controls.Add(right, 2, 0);
            left.BackColor = right.BackColor = Dark.Panel;

            // Bottom bar: the count, then the actions on the selected lists.
            Setup(_pick, Lang.T("선택한 목록으로 드라이버팩 고르기"), Pick);
            _pick.Tag = Dark.AccentTag;
            Setup(_merge, Lang.T("합쳐 저장"), Merge);
            Setup(_share, Lang.T("공유용으로 저장"), ShareLists);
            Setup(_rename, Lang.T("이름 바꾸기 (F2)"), StartRename);
            Setup(_delete, Lang.T("삭제"), Delete);
            var bottom = Dark.Row(6);
            bottom.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 100);
            bottom.Controls.Add(_summary, 0, 0);
            bottom.Controls.Add(_delete, 1, 0);
            bottom.Controls.Add(_rename, 2, 0);
            bottom.Controls.Add(_share, 3, 0);
            bottom.Controls.Add(_merge, 4, 0);
            bottom.Controls.Add(_pick, 5, 0);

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

            _folder.Text = DriverService.LastListFolder;
            Shown += delegate { if (Directory.Exists(_folder.Text)) Reload(); };
            ShowDevices();
        }

        void StartRename()
        {
            var item = _files.FocusedItem ?? (_files.SelectedItems.Count > 0 ? _files.SelectedItems[0] : null);
            if (item != null) item.BeginEdit();
        }

        // The .drvlist extension is added if left out, so the folder pick still finds the file.
        void Rename(ListViewItem item, string label)
        {
            string old = (string)item.Tag, ext = DriverService.DeviceListExt, name = label.Trim();
            if (!name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name += ext;
            if (name.Length == ext.Length || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Log(Lang.T("쓸 수 없는 이름입니다: ") + label); return; }
            string target = Path.Combine(Path.GetDirectoryName(old), name);
            if (string.Equals(target, old, StringComparison.Ordinal)) return;
            try { File.Move(old, target); }   // fails if another file has that name
            catch (Exception ex) { Log(Lang.T("이름을 바꾸지 못함 ") + Path.GetFileName(old) + ": " + ex.Message); return; }
            PcDevices pc;
            if (_loaded.TryGetValue(old, out pc)) { _loaded.Remove(old); _loaded[target] = pc; }
            item.Tag = target;
            BeginInvoke((Action)(() => item.Text = name));   // after the edit box closes, which keeps the old text
            Log(string.Format(Lang.T("이름 바꿈: {0} -> {1}"), Path.GetFileName(old), name));
        }

        internal static void Columns(ListView v, float k, params object[] nameWidth)
        {
            v.Dock = DockStyle.Fill; v.View = View.Details; v.FullRowSelect = true; v.HideSelection = false;
            for (int i = 0; i < nameWidth.Length; i += 2) v.Columns.Add((string)nameWidth[i], (int)((int)nameWidth[i + 1] * k));
        }

        static void Setup(Button b, string text, Action onClick)
        {
            b.Text = text; b.AutoSize = true;
            b.Click += delegate { onClick(); };
        }

        void Log(string text) { _log.AppendText(text + Environment.NewLine); }

        string[] Selected() { return _files.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToArray(); }

        async void Reload()
        {
            string dir = _folder.Text.Trim().Trim('"');
            if (!Directory.Exists(dir)) { Log(Lang.T("폴더가 없습니다: ") + dir); return; }
            DriverService.RememberListFolder(dir);
            UseWaitCursor = true;
            var lines = new List<string>();
            var loaded = await Task.Run(() =>
            {
                var d = new Dictionary<string, PcDevices>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in DriverService.DeviceListFiles(dir))
                    try { d[f] = DriverService.LoadDeviceList(f); }
                    catch (Exception ex) { d[f] = null; lines.Add(Lang.T("읽지 못함 ") + Path.GetFileName(f) + ": " + ex.Message); }
                return d;
            });
            UseWaitCursor = false;
            _loaded = loaded;
            _files.BeginUpdate();
            _files.Items.Clear();
            foreach (var kv in loaded)
            {
                var pc = kv.Value;
                var names = pc == null ? new string[0] : DriverService.ComputersOf(pc).ToArray();
                _files.Items.Add(new ListViewItem(new[]
                {
                    Path.GetFileName(kv.Key), pc == null ? "" : pc.Devices.Count.ToString(CultureInfo.InvariantCulture),
                    pc == null ? Lang.T("(읽지 못함)") : names.Length == 1 ? names[0] : string.Format(Lang.T("{0}대: {1}"), names.Length, string.Join(", ", names)),
                }) { Tag = kv.Key });
            }
            _files.EndUpdate();
            ShowDevices();
            foreach (var l in lines) Log(l);
            Log(string.Format(Lang.T("{0}: 목록 {1}개"), dir, loaded.Count));
        }

        // The devices of the selected lists (several: each device once per list).
        void ShowDevices()
        {
            var files = Selected();
            var lists = files.Select(f => { PcDevices pc; return _loaded.TryGetValue(f, out pc) ? pc : null; }).Where(pc => pc != null).ToList();
            _devices.SetDevices(lists.SelectMany(pc => pc.Devices));
            _title.Text = files.Length == 0 ? Lang.T("장치") : files.Length == 1 ? string.Format(Lang.T("{0}의 장치"), Path.GetFileNameWithoutExtension(files[0])) : string.Format(Lang.T("목록 {0}개의 장치"), files.Length);
            _count.Text = files.Length == 0 ? Lang.T("왼쪽에서 목록을 고르세요") : string.Format(Lang.T("{0}개"), _devices.DeviceCount);
            _summary.Text = string.Format(Lang.T("목록 {0}개, 선택 {1}개"), _files.Items.Count, files.Length);
            foreach (var b in new[] { _pick, _merge, _share, _delete }) b.Enabled = files.Length > 0;
            _rename.Enabled = files.Length == 1;
            // The selected list's details (several: their totals).
            _inName.Text = files.Length == 0 ? Lang.T("목록을 고르세요") : files.Length == 1 ? Path.GetFileName(files[0]) : string.Format(Lang.T("목록 {0}개"), files.Length);
            var pcs = lists.SelectMany(DriverService.ComputersOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _inSub.Text = pcs.Count == 0 ? "" : pcs.Count == 1 ? pcs[0] : string.Format(Lang.T("PC {0}대: {1}"), pcs.Count, string.Join(", ", pcs.Take(12)) + (pcs.Count > 12 ? ", ..." : ""));
            if (files.Length == 1 && lists.Count == 1)
            {
                var pc = lists[0];
                _inStats.Text = string.Format(Lang.T("Windows {0}\n사양 키 {1}\n장치 {2}개\n수정 {3:yyyy-MM-dd HH:mm}"), pc.Os, string.IsNullOrEmpty(pc.Profile) ? Lang.T("없음") : pc.Profile,
                                              pc.Devices.Count, File.GetLastWriteTime(files[0]));
            }
            else _inStats.Text = files.Length > 1 ? string.Format(Lang.T("장치 {0}개 (목록마다 따로 셈)"), _devices.DeviceCount) : files.Length == 1 ? Lang.T("읽지 못한 목록입니다") : "";
            _inPath.Text = files.Length == 1 ? files[0] : files.Length > 1 ? Path.GetDirectoryName(files[0]) : "";
        }

        void Delete()
        {
            var files = Selected();
            if (files.Length == 0) return;
            if (Dark.Message(this, string.Format(Lang.T("장치 목록 {0}개를 삭제할까요?\r\n\r\n{1}"), files.Length, string.Join("\r\n", files.Take(10).Select(Path.GetFileName)) + (files.Length > 10 ? "\r\n..." : "")),
                                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            foreach (var f in files)
                try { File.Delete(f); Log(Lang.T("삭제: ") + Path.GetFileName(f)); }
                catch (Exception ex) { Log(Lang.T("삭제하지 못함 ") + Path.GetFileName(f) + ": " + ex.Message); }
            Reload();
        }

        async void Merge()
        {
            var files = Selected();
            if (files.Length == 0) { Log(Lang.T("합칠 목록을 고르세요.")); return; }
            var outDir = Path.Combine(Path.GetDirectoryName(files[0]), "merged");
            var lines = new List<string>();
            try
            {
                int read = await Task.Run(() => DriverService.MergeListFiles(files, outDir, lines.Add));
                foreach (var l in lines) Log(l);
                Log(string.Format(Lang.T("목록 {0}개를 합쳐 {1}에 저장했습니다."), read, outDir));
            }
            catch (Exception ex) { Log(Lang.T("합치지 못했습니다: ") + ex.Message); }
        }

        // The selected lists without what tells whose they are (DriverService.ForSharing), under new names in "shared".
        void ShareLists()
        {
            var lists = Selected().Select(f => { PcDevices pc; return _loaded.TryGetValue(f, out pc) ? pc : null; }).Where(pc => pc != null).ToList();
            if (lists.Count == 0) { Log(Lang.T("공유할 목록을 고르세요.")); return; }
            var outDir = Path.Combine(Path.GetDirectoryName(Selected()[0]), "shared");
            try
            {
                Directory.CreateDirectory(outDir);
                foreach (var pc in lists)
                {
                    var shared = DriverService.ForSharing(pc);
                    DriverService.SaveDeviceList(Path.Combine(outDir, (DriverService.ComputersOf(shared).FirstOrDefault() ?? "PC") + DriverService.DeviceListExt), shared);
                }
                Log(string.Format(Lang.T("목록 {0}개를 PC 이름, 일련번호, 블루투스 주소 없이 {1}에 저장했습니다."), lists.Count, outDir));
            }
            catch (Exception ex) { Log(Lang.T("공유용으로 저장하지 못했습니다: ") + ex.Message); }
        }

        void Pick()
        {
            var files = Selected();
            if (files.Length == 0) { Log(Lang.T("드라이버를 고를 목록을 고르세요.")); return; }
            _openPack().PickWhenLoaded(files);
        }
    }

    // Devices as Device Manager shows them: a header per class that folds (click, Enter, ←/→),
    // then its devices by name. Classes start folded; opened ones stay open when the devices change.
    sealed class DeviceTree : ListView
    {
        static string Title { get { return Lang.T("장치 종류 / 장치"); } }
        readonly HashSet<string> _opened = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        List<DeviceInfo> _all = new List<DeviceInfo>();
        Font _bold;

        public DeviceTree(float k)
        {
            Dark.DrawHeader(this);
            ListsForm.Columns(this, k, Title, 300, Lang.T("드라이버 INF"), 110, Lang.T("날짜"), 80, Lang.T("버전"), 110, Lang.T("오류"), 40, Lang.T("하드웨어 ID"), 360);
            MouseClick += (s, e) => { var hit = HitTest(e.Location).Item; if (hit != null && hit.Tag is string) Fold(hit); };
            KeyDown += (s, e) =>
            {
                var item = FocusedItem;
                if (item == null || !(item.Tag is string)) return;
                bool open = _opened.Contains((string)item.Tag);
                if (e.KeyCode == Keys.Enter || (e.KeyCode == Keys.Left && open) || (e.KeyCode == Keys.Right && !open)) { Fold(item); e.Handled = true; }
            };
        }

        public int DeviceCount { get { return _all.Count; } }

        public void SetDevices(IEnumerable<DeviceInfo> devices) { _all = devices.ToList(); Rebuild(); }

        void Rebuild()
        {
            if (_bold == null) _bold = new Font(Font, FontStyle.Bold);
            bool anyGuessed = false;
            var groups = _all.GroupBy(d => { bool g; var c = DriverService.DeviceClass(d, out g); anyGuessed |= g; return c; }, StringComparer.CurrentCultureIgnoreCase)
                             .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
            int top = TopItem == null ? 0 : TopItem.Index;
            BeginUpdate();
            Items.Clear();
            foreach (var g in groups)
            {
                bool open = _opened.Contains(g.Key);
                Items.Add(new ListViewItem((open ? "▼ " : "▶ ") + g.Key + " (" + g.Count() + ")") { Font = _bold, Tag = g.Key });
                if (open)
                    foreach (var d in g.OrderBy(d => d.Name ?? d.DeviceId, StringComparer.CurrentCultureIgnoreCase))
                        Items.Add(new ListViewItem(new[]
                        {
                            "      " + (d.Name ?? d.DeviceId), d.DriverInf ?? Lang.T("(없음)"),
                            d.DriverDate == DateTime.MinValue ? "" : d.DriverDate.ToString("yyyy-MM-dd"), d.DriverVersion == null ? "" : d.DriverVersion.ToString(),
                            d.ErrorCode == 0 ? "" : d.ErrorCode.ToString(CultureInfo.InvariantCulture), d.HardwareIds.FirstOrDefault() ?? "",
                        }));
            }
            EndUpdate();
            if (Items.Count > 0) TopItem = Items[Math.Min(top, Items.Count - 1)];
            Columns[0].Text = anyGuessed ? Title + Lang.T(" (종류 정보 없는 목록은 ID로 추정)") : Title;
        }

        void Fold(ListViewItem header)
        {
            var key = (string)header.Tag;
            if (!_opened.Remove(key)) _opened.Add(key);
            Rebuild();
            var again = Items.Cast<ListViewItem>().FirstOrDefault(i => key.Equals(i.Tag));
            if (again != null) { again.Focused = again.Selected = true; }
        }
    }
}
