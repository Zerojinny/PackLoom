using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    // Driver pack builder: list every INF of a folder or pack file, tick some (one at a time or
    // a whole OS / architecture / device class / provider at once), and write the ticked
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
        readonly Button _all = new Button(), _none = new Button(), _make = new Button();
        readonly ComboBox _format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ComboBox _split = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Label _status = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        readonly TextBox _log = new TextBox();
        List<InfSummary> _rows = new List<InfSummary>();
        bool[] _ticked = new bool[0];   // per row; the list is virtual (tens of thousands of INFs)
        string _loadedSource;
        bool _sync, _syncQueued;   // _sync: the code is ticking, not the user

        public PackForm(string initialSource)
        {
            Text = "드라이버팩 만들기";
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(1100 * k), (int)(720 * k));
            MinimumSize = new Size((int)(760 * k), (int)(480 * k));
            StartPosition = FormStartPosition.CenterParent;

            var sourceRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 5 };
            sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sourceRow.Controls.Add(new Label { Text = "드라이버 소스:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _source.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _source.Text = initialSource;
            sourceRow.Controls.Add(_source, 1, 0);
            Setup(_browseFolder, "폴더...", () =>
            {
                using (var f = new FolderBrowserDialog { Description = "드라이버 폴더 (안의 .zip/.7z/.wim 포함)" })
                    if (f.ShowDialog(this) == DialogResult.OK) { _source.Text = f.SelectedPath; LoadList(); }
            });
            Setup(_browseFile, "파일...", () =>
            {
                using (var f = new OpenFileDialog { Title = "드라이버 팩", Filter = "드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim" })
                    if (f.ShowDialog(this) == DialogResult.OK) { _source.Text = f.FileName; LoadList(); }
            });
            Setup(_load, "목록 읽기", LoadList);
            sourceRow.Controls.Add(_browseFolder, 2, 0);
            sourceRow.Controls.Add(_browseFile, 3, 0);
            sourceRow.Controls.Add(_load, 4, 0);

            // Left: one list per grouping; ticking a value ticks every driver with it.
            var groupPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = GroupNames.Length * 2 };
            for (int g = 0; g < GroupNames.Length; g++)
            {
                groupPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                groupPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
                groupPanel.Controls.Add(new Label { Text = GroupNames[g] + " (체크 = 모두 선택)", AutoSize = true, Margin = new Padding(0, 6, 0, 2) }, 0, 2 * g);
                groupPanel.Controls.Add(_groups[g], 0, 2 * g + 1);
                int dim = g;
                _groups[g].ItemCheck += (s, e) =>
                {
                    if (_sync) return;
                    bool select = e.CurrentValue != CheckState.Checked;
                    e.NewValue = select ? CheckState.Checked : CheckState.Unchecked;
                    string value = ((GroupItem)_groups[dim].Items[e.Index]).Value;
                    SetRows(row => GroupKeys[dim](row).Contains(value, StringComparer.OrdinalIgnoreCase), select);
                };
            }

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            // Virtual list with its own check images: setting Checked on 50k real items hangs the window.
            _list.VirtualMode = true;
            _list.StateImageList = CheckImages((int)(16 * k));
            _list.RetrieveVirtualItem += (s, e) =>
            {
                var r = _rows[e.ItemIndex];
                e.Item = new ListViewItem(new[]
                {
                    r.Record.Path, r.Class, r.Provider, r.DriverVer, string.Join(", ", r.Os), string.Join(", ", r.Arch),
                }) { StateImageIndex = _ticked[e.ItemIndex] ? 1 : 0 };
            };
            _list.MouseClick += (s, e) =>
            {
                var hit = _list.HitTest(e.Location);
                if (hit.Item != null && hit.Location == ListViewHitTestLocations.StateImage) Toggle(new[] { hit.Item.Index });
            };
            _list.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Space || _list.SelectedIndices.Count == 0) return;
                Toggle(_list.SelectedIndices.Cast<int>().ToArray());
                e.Handled = true;
            };
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            _list.Columns.Add("INF", (int)(380 * k));
            _list.Columns.Add("장치 종류", (int)(100 * k));
            _list.Columns.Add("제공자", (int)(140 * k));
            _list.Columns.Add("날짜, 버전", (int)(160 * k));
            _list.Columns.Add("OS", (int)(110 * k));
            _list.Columns.Add("아키텍처", (int)(90 * k));

            var split = new SplitContainer { Dock = DockStyle.Fill };
            split.Panel1.Controls.Add(groupPanel);
            split.Panel2.Controls.Add(_list);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            Setup(_all, "모두 선택", () => SetRows(r => true, true));
            Setup(_none, "모두 해제", () => SetRows(r => true, false));
            _format.Items.AddRange(new object[] { ".zip", ".7z", ".wim" });
            _format.SelectedIndex = 0;
            _split.Items.AddRange(SplitNames);
            _split.SelectedIndex = 0;
            _split.Width = (int)(170 * k);
            Setup(_make, "만들기...", Make);
            actions.Controls.AddRange(new Control[]
            {
                _all, _none,
                new Label { Text = "형식:", AutoSize = true, Margin = new Padding(24, 7, 3, 3) }, _format, _split, _make, _status,
            });
            _status.Margin = new Padding(12, 7, 3, 3);

            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.WordWrap = false;
            _log.Height = (int)(110 * k);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(6) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, (int)(110 * k)));
            root.Controls.Add(sourceRow, 0, 0);
            root.Controls.Add(split, 0, 1);
            root.Controls.Add(actions, 0, 2);
            root.Controls.Add(_log, 0, 3);
            Controls.Add(root);
            Shown += delegate
            {
                split.SplitterDistance = (int)(260 * k);
                if (DriverService.SourceExists(_source.Text.Trim().Trim('"'))) LoadList();
            };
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
                _rows = rows;
                _loadedSource = src;
                _sync = true;
                _ticked = new bool[rows.Count];
                _list.VirtualListSize = rows.Count;
                _list.Invalidate();
                for (int g = 0; g < _groups.Length; g++)
                {
                    _groups[g].Items.Clear();
                    _groups[g].Items.AddRange(rows.SelectMany(r => GroupKeys[g](r).Distinct(StringComparer.OrdinalIgnoreCase)).GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => g == 0 ? DriverService.OsOrder(x.Key) : 0).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(x => (object)new GroupItem { Value = x.Key, Count = x.Count() }).ToArray());
                }
                _sync = false;
                Log(string.Format("{0}: INF {1}개", src, rows.Count));
                SetBusy(false, "");
            }
            catch (Exception ex)
            {
                _sync = false;
                Log("목록을 읽지 못했습니다: " + ex.Message);
                SetBusy(false, "");
            }
        }

        void SetRows(Func<InfSummary, bool> which, bool tick)
        {
            for (int i = 0; i < _rows.Count; i++)
                if (which(_rows[i])) _ticked[i] = tick;
            _list.Invalidate();
            QueueSync();
        }

        // Click on a row's box, or Space on the selected rows: tick them all unless all are ticked.
        void Toggle(int[] rows)
        {
            bool tick = !rows.All(i => _ticked[i]);
            foreach (int i in rows) _ticked[i] = tick;
            _list.Invalidate();
            QueueSync();
        }

        static ImageList CheckImages(int size)
        {
            var images = new ImageList { ImageSize = new Size(size, size), ColorDepth = ColorDepth.Depth32Bit };
            foreach (var state in new[] { System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal, System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal })
            {
                var bmp = new Bitmap(size, size);
                using (var g = Graphics.FromImage(bmp))
                {
                    var box = CheckBoxRenderer.GetGlyphSize(g, state);
                    CheckBoxRenderer.DrawCheckBox(g, new Point((size - box.Width) / 2, (size - box.Height) / 2), state);
                }
                images.Images.Add(bmp);
            }
            return images;
        }

        // Group values show checked when all their drivers are ticked, grey when some are.
        void QueueSync()
        {
            if (_syncQueued) return;
            _syncQueued = true;
            BeginInvoke((Action)(() =>
            {
                _syncQueued = false;
                _sync = true;
                for (int g = 0; g < _groups.Length; g++)
                {
                    var ticked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < _rows.Count; i++)
                        if (_ticked[i])
                            foreach (var v in GroupKeys[g](_rows[i]).Distinct(StringComparer.OrdinalIgnoreCase)) { int n; ticked.TryGetValue(v, out n); ticked[v] = n + 1; }
                    for (int j = 0; j < _groups[g].Items.Count; j++)
                    {
                        var item = (GroupItem)_groups[g].Items[j];
                        int n;
                        ticked.TryGetValue(item.Value, out n);
                        _groups[g].SetItemCheckState(j, n == 0 ? CheckState.Unchecked : n == item.Count ? CheckState.Checked : CheckState.Indeterminate);
                    }
                }
                _sync = false;
                UpdateStatus();
            }));
        }

        List<InfSummary> Ticked()
        {
            return Enumerable.Range(0, _rows.Count).Where(i => _ticked[i]).Select(i => _rows[i]).ToList();
        }

        void UpdateStatus()
        {
            _status.Text = string.Format("선택한 INF {0}개 / {1}개", _rows.Count == 0 ? 0 : Ticked().Count, _rows.Count);
        }

        async void Make()
        {
            var picked = Ticked();
            if (picked.Count == 0) { MessageBox.Show(this, "드라이버를 하나 이상 체크하세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string ext = (string)_format.SelectedItem, src = _loadedSource;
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
            foreach (var c in new Control[] { _source, _browseFolder, _browseFile, _load, _all, _none, _format, _split, _make, _list })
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
}
