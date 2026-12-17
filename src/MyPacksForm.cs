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
    // Layout (UI design F): top = folder; left = my packs; center = the selected pack's INFs;
    // right = the pack, the source to compare with, the log; bottom = the actions.
    sealed class MyPacksForm : Form
    {
        readonly PackForm _packWindow;
        readonly TextBox _folder = new TextBox(), _source = new TextBox(), _log = new TextBox();
        readonly ListView _packs = new ListView(), _infs = new ListView();
        readonly Button _browse = new Button(), _refresh = new Button(), _browseSource = new Button(), _check = new Button(), _rebuild = new Button(), _addRecord = new Button();
        readonly Label _title = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) };
        readonly Label _count = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted, Margin = new Padding(3, 8, 3, 3) };
        readonly Label _inName = new Label { AutoSize = true }, _inSub = new Label { AutoSize = true, ForeColor = Dark.Muted },
                       _inSource = new Label { AutoSize = true, ForeColor = Dark.Muted };
        readonly Label _summary = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted };
        List<PackUpdate> _updates;   // the last check, of _checkedPack against _checkedSource
        PackManifest _checkedPack, _shownPack;
        string _checkedSource;

        public MyPacksForm(PackForm packWindow)
        {
            _packWindow = packWindow;
            Text = "내 팩 관리";
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(1240 * k), (int)(720 * k));
            MinimumSize = new Size((int)(900 * k), (int)(480 * k));
            StartPosition = FormStartPosition.CenterParent;

            var top = Dark.Row(6);
            top.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100);
            top.Controls.Add(Dark.Heading(this, "내 팩", 1), 0, 0);
            top.Controls.Add(new Label { Text = "폴더", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted }, 1, 0);
            _folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _folder.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Reload(); } };
            top.Controls.Add(_folder, 2, 0);
            Setup(_browse, "폴더...", () =>
            {
                var picked = Dark.PickFolder(this, "내가 만든 드라이버팩이 있는 폴더", _folder.Text);
                if (picked != null) { _folder.Text = picked; Reload(); }
            });
            Setup(_refresh, "새로 고침", Reload);
            Setup(_addRecord, "기록 만들기...", AddRecords);
            top.Controls.Add(_browse, 3, 0);
            top.Controls.Add(_refresh, 4, 0);
            top.Controls.Add(_addRecord, 5, 0);

            // Left: my packs.
            ListsForm.Columns(_packs, k, "팩", 150, "만든 날", 110, "INF", 45, "크기", 65);
            _packs.MultiSelect = false;
            Dark.DrawHeader(_packs);
            _packs.SelectedIndexChanged += delegate { ShowPack(); };
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(8 * k)) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(Dark.Caption("기록(drvpack.txt)이 있는 팩"), 0, 0);
            left.Controls.Add(_packs, 0, 1);

            // Center: the selected pack's INFs, and how each stands against the source.
            ListsForm.Columns(_infs, k, "장치", 200, "상태", 150, "버전", 140, "새 버전", 140, "종류", 100, "팩 안 경로", 300);
            Dark.DrawHeader(_infs);
            _infs.ShowItemToolTips = true;
            _title.Font = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0), Padding = new Padding(4) };
            bar.Controls.AddRange(new Control[] { _title, _count });
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding((int)(6 * k), 0, (int)(6 * k), (int)(6 * k)) };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            center.Controls.Add(bar, 0, 0);
            center.Controls.Add(_infs, 0, 1);

            // Right: the pack, the source to compare with (its own by default), the log.
            _inName.Font = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold);
            int wide = (int)(300 * k);
            foreach (var l in new[] { _inName, _inSub, _inSource }) { l.MaximumSize = new Size(wide, 0); l.Margin = new Padding(3, 2, 3, 4); }
            _source.Dock = DockStyle.Fill;
            Setup(_browseSource, "소스 폴더...", () =>
            {
                var picked = Dark.PickFolder(this, "비교할 드라이버 소스 (새 SDIO drivers 폴더 등)", DriverService.BrowseStart(_source.Text));
                if (picked != null) _source.Text = picked;
            });
            _log.Multiline = true; _log.ReadOnly = true; _log.ScrollBars = ScrollBars.Vertical;
            _log.Dock = DockStyle.Fill;
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(10 * k)) };
            foreach (var c in new Control[] { Dark.Caption("선택한 팩"), _inName, _inSub, Dark.Caption("만든 소스"), _inSource,
                                              Dark.Caption("비교할 소스 (폴더나 팩 파일)"), _source, _browseSource, Dark.Caption("로그") })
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

            // Bottom bar: the check's summary, then check and rebuild.
            Setup(_check, "새 버전 확인", Check);
            Setup(_rebuild, "다시 만들기...", Rebuild);
            _rebuild.Tag = Dark.AccentTag;
            var bottom = Dark.Row(3);
            bottom.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 100);
            bottom.Controls.Add(_summary, 0, 0);
            bottom.Controls.Add(_check, 1, 0);
            bottom.Controls.Add(_rebuild, 2, 0);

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

            _folder.Text = DriverService.MyPackFolder;
            Shown += delegate { if (Directory.Exists(_folder.Text)) Reload(); };
            ShowPack();
        }

        static void Setup(Button b, string text, Action onClick)
        {
            b.Text = text; b.AutoSize = true;
            b.Click += delegate { onClick(); };
        }

        void Log(string text) { _log.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, text)); }

        PackManifest Selected() { return _packs.SelectedItems.Count > 0 ? (PackManifest)_packs.SelectedItems[0].Tag : null; }

        void SetBusy(bool busy)
        {
            foreach (var c in new Control[] { _folder, _browse, _refresh, _addRecord, _packs, _source, _browseSource, _check, _rebuild }) c.Enabled = !busy;
            UseWaitCursor = busy;
            if (!busy) ShowPack();
        }

        async void Reload()
        {
            string dir = _folder.Text.Trim().Trim('"');
            if (!Directory.Exists(dir)) { Log("폴더가 없습니다: " + dir); return; }
            DriverService.RememberMyPackFolder(dir);
            SetBusy(true);
            _summary.Text = "팩의 기록을 읽는 중...";
            var errors = new List<string>();
            List<PackManifest> packs;
            try { packs = await Task.Run(() => DriverService.ListMyPacks(dir, errors)); }
            catch (Exception ex) { Log("팩을 읽지 못했습니다: " + ex.Message); packs = new List<PackManifest>(); }
            foreach (var e in errors) Log("읽지 못함: " + e);
            _packs.BeginUpdate();
            _packs.Items.Clear();
            foreach (var m in packs)
                _packs.Items.Add(new ListViewItem(new[]
                {
                    Path.GetFileName(m.File), m.Created == DateTime.MinValue ? "" : m.Created.ToString("yyyy-MM-dd HH:mm"),
                    m.Infs.Count.ToString(), SizeText(new FileInfo(m.File).Length)
                }) { Tag = m });
            _packs.EndUpdate();
            Log(string.Format("{0}: 내 팩 {1}개", dir, packs.Count));
            SetBusy(false);
            if (_packs.Items.Count > 0) _packs.Items[0].Selected = true;
        }

        // Records for packs made without one, so they show here: each INF's source path is looked up in the
        // source box's source (else the last one used), or left out when the user says so.
        async void AddRecords()
        {
            string[] files;
            using (var dlg = new OpenFileDialog { Title = "기록을 만들 드라이버팩", Multiselect = true, Filter = "드라이버 팩 (*.7z;*.zip)|*.7z;*.zip",
                                                  InitialDirectory = Directory.Exists(_folder.Text) ? _folder.Text : "" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                files = dlg.FileNames;
            }
            string src = _source.Text.Trim().Trim('"');
            if (!DriverService.SourceExists(src)) src = DriverService.LastSource;
            if (DriverService.SourceExists(src))
            {
                var answer = Dark.Message(this, string.Format("팩을 만든 소스에서 각 INF의 원래 경로를 찾습니다.\n\n소스: {0}\n\n" +
                                                              "[예] 이 소스로 찾기   [아니요] 소스 없이 만들기\n(다른 소스는 취소하고 오른쪽 '비교할 소스'를 바꾸세요)", src),
                                          Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.No) src = "";
            }
            else src = "";
            SetBusy(true);
            _summary.Text = "팩에 기록을 넣는 중...";
            int made = 0;
            foreach (var f in files)
                try
                {
                    int n = await Task.Run(() => DriverService.AddRecord(f, src, line => BeginInvoke((Action)(() => Log("  " + line)))));
                    Log(string.Format("기록을 만들었습니다: {0} (INF {1}개)", Path.GetFileName(f), n));
                    made++;
                }
                catch (Exception ex) { Log(Path.GetFileName(f) + ": 기록을 만들지 못했습니다: " + ex.Message); }
            SetBusy(false);
            if (made == 0) return;
            string dir = Path.GetDirectoryName(files[0]);
            if (!string.Equals(_folder.Text.Trim().Trim('"'), dir, StringComparison.OrdinalIgnoreCase)) _folder.Text = dir;
            Reload();
        }

        static string SizeText(long bytes)
        {
            return bytes >= 1L << 30 ? string.Format("{0:0.0} GB", bytes / (double)(1L << 30)) : string.Format("{0:0.0} MB", bytes / (double)(1L << 20));
        }

        // The selected pack's INFs; with a check of it, how each stands.
        void ShowPack()
        {
            var m = Selected();
            if (m != _checkedPack) _updates = null;
            bool newPack = m != _shownPack;
            _shownPack = m;
            _infs.BeginUpdate();
            _infs.Items.Clear();
            if (m != null)
            {
                var byEntry = _updates == null ? null : _updates.ToDictionary(u => u.Entry);
                foreach (var e in m.Infs)
                {
                    PackUpdate u = null;
                    if (byEntry != null) byEntry.TryGetValue(e, out u);
                    var item = new ListViewItem(new[]
                    {
                        e.Device.Length > 0 ? e.Device : e.PackPath.Substring(e.PackPath.LastIndexOf('/') + 1),
                        u == null ? "" : u.Status, e.DriverVer, u == null ? "" : u.NewVer, e.Class, e.PackPath
                    }) { Tag = e };
                    if (u != null)
                    {
                        item.ToolTipText = u.Paths.Count == 0 ? "소스에 이 드라이버가 없습니다" : "다시 만들 때 쓸 소스 INF:\n" + string.Join("\n", u.Paths);
                        if (u.Newer) item.ForeColor = Dark.Info;
                        else if (u.Missing) item.ForeColor = Dark.Bad;
                    }
                    _infs.Items.Add(item);
                }
            }
            _infs.EndUpdate();
            _title.Text = m == null ? "팩을 고르세요" : Path.GetFileName(m.File);
            _count.Text = m == null ? "" : string.Format("INF {0}개", m.Infs.Count);
            _inName.Text = m == null ? "" : Path.GetFileName(m.File);
            _inSub.Text = m == null ? "" : string.Format("{0} · INF {1}개 · {2}{3}", m.Created == DateTime.MinValue ? "만든 날 모름" : m.Created.ToString("yyyy-MM-dd HH:mm"), m.Infs.Count, SizeText(new FileInfo(m.File).Length),
                                                         m.PcLists > 0 ? string.Format("\nPC 목록 {0}개 · {1}로 고름 (INF {2}개)", m.PcLists, PackForm.ModeNames[(int)m.PickMode], m.Infs.Count(e => e.FromPcs)) : "");
            _inSource.Text = m == null ? "" : m.Source;
            if (newPack && m != null) _source.Text = m.Source;
            _check.Enabled = _rebuild.Enabled = m != null;
            if (_updates == null) _summary.Text = m == null ? "" : "'새 버전 확인'을 누르면 비교할 소스에서 더 새 드라이버를 찾습니다.";
            else _summary.Text = string.Format("{0} 기준: 새 버전 {1}개, 같음 {2}개, 소스에 없음 {3}개", _checkedSource,
                                               _updates.Count(u => u.Newer), _updates.Count(u => !u.Newer && !u.Missing), _updates.Count(u => u.Missing));
        }

        async void Check()
        {
            var m = Selected();
            string src = _source.Text.Trim().Trim('"');
            if (m == null) return;
            if (!DriverService.SourceExists(src)) { Log("비교할 소스가 없습니다: " + src); return; }
            SetBusy(true);
            _summary.Text = "소스와 비교하는 중... (소스를 처음 읽으면 오래 걸릴 수 있습니다)";
            Log(string.Format("{0} ↔ {1}", Path.GetFileName(m.File), src));
            try
            {
                _updates = await Task.Run(() => DriverService.CheckPack(m, src, line => BeginInvoke((Action)(() => Log("  " + line)))));
                _checkedSource = src;
                _checkedPack = m;
            }
            catch (Exception ex) { Log("비교하지 못했습니다: " + ex.Message); _updates = null; }
            SetBusy(false);
        }

        // The drivers to build the pack from now: newer ones in place of old, the rest as they are, in the
        // driver pack window with that source, to look over and make under the same name.
        void Rebuild()
        {
            var m = Selected();
            if (m == null) return;
            if (_updates == null || _checkedSource == null) { Dark.Message(this, "먼저 '새 버전 확인'으로 소스와 비교하세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            // INFs picked for the pack's PC lists are picked again for them; the update check decides only the rest.
            bool pcs = m.PcLists > 0;
            var manual = _updates.Where(u => !pcs || !u.Entry.FromPcs).ToList();
            int missing = manual.Count(u => u.Paths.Count == 0);
            if (missing > 0 && Dark.Message(this, string.Format("INF {0}개는 이 소스에 없어서 다시 만든 팩에서 빠집니다.\n(빨간 줄, 일부 ID만 없는 것은 남은 ID로 만듭니다)\n\n계속할까요?", missing),
                                            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            string sel;
            string[] pcFiles = null;
            try
            {
                sel = DriverService.RebuildSelection(_checkedSource, manual);
                if (pcs) pcFiles = DriverService.ExtractPcLists(m.File);
            }
            catch (Exception ex) { Log("다시 만들 목록을 만들지 못했습니다: " + ex.Message); return; }
            Log(string.Format("다시 만들기: 소스 INF {0}개를 드라이버팩 창에 체크합니다{1}", manual.SelectMany(u => u.Paths).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                              pcs ? string.Format(", PC 목록 {0}개로 다시 고릅니다", pcFiles.Length) : ""));
            _packWindow.Rebuild(sel, m.File, pcs ? pcFiles : null, m.PickMode);
        }
    }
}
