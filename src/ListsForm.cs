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
    sealed class ListsForm : Form
    {
        readonly TextBox _folder = new TextBox();
        readonly ListView _files = new ListView();
        readonly DeviceTree _devices;
        readonly Button _browse = new Button(), _refresh = new Button(), _delete = new Button(), _rename = new Button(), _merge = new Button(), _pick = new Button();
        readonly TextBox _log = new TextBox();
        readonly Func<PackForm> _openPack;
        Dictionary<string, PcDevices> _loaded = new Dictionary<string, PcDevices>(StringComparer.OrdinalIgnoreCase);

        public ListsForm(Func<PackForm> openPack)
        {
            _openPack = openPack;
            Text = "저장한 장치 목록 관리";
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(1000 * k), (int)(640 * k));
            StartPosition = FormStartPosition.CenterParent;

            var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4 };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(new Label { Text = "폴더:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _folder.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Reload(); } };
            top.Controls.Add(_folder, 1, 0);
            Setup(_browse, "폴더...", () =>
            {
                using (var f = new FolderBrowserDialog { Description = "PC 장치 목록(*" + DriverService.DeviceListExt + ") 폴더", SelectedPath = _folder.Text })
                    if (f.ShowDialog(this) == DialogResult.OK) { _folder.Text = f.SelectedPath; Reload(); }
            });
            Setup(_refresh, "새로 고침", Reload);
            top.Controls.Add(_browse, 2, 0);
            top.Controls.Add(_refresh, 3, 0);

            Columns(_files, k, "파일", 230, "PC", 160, "Windows", 150, "사양 키", 140, "장치", 50, "수정 시각", 130);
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
            _devices = new DeviceTree(k);
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
            split.Panel1.Controls.Add(_files);
            split.Panel2.Controls.Add(_devices);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            Setup(_pick, "선택한 목록으로 드라이버팩 고르기", Pick);
            _pick.Tag = Dark.AccentTag;
            Setup(_merge, "선택한 목록 병합해 저장", Merge);
            Setup(_delete, "선택한 목록 삭제", Delete);
            Setup(_rename, "이름 바꾸기 (F2)", StartRename);
            actions.Controls.AddRange(new Control[] { _pick, _merge, _rename, _delete });

            _log.Multiline = true; _log.ReadOnly = true; _log.ScrollBars = ScrollBars.Vertical;
            _log.Dock = DockStyle.Fill; _log.Height = (int)(90 * k);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90 * k));
            layout.Controls.Add(top, 0, 0);
            layout.Controls.Add(split, 0, 1);
            layout.Controls.Add(actions, 0, 2);
            layout.Controls.Add(_log, 0, 3);
            Controls.Add(layout);
            Dark.Apply(this);

            _folder.Text = DriverService.LastListFolder;
            Shown += delegate { if (Directory.Exists(_folder.Text)) Reload(); };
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
            if (name.Length == ext.Length || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Log("쓸 수 없는 이름입니다: " + label); return; }
            string target = Path.Combine(Path.GetDirectoryName(old), name);
            if (string.Equals(target, old, StringComparison.Ordinal)) return;
            try { File.Move(old, target); }   // fails if another file has that name
            catch (Exception ex) { Log("이름을 바꾸지 못함 " + Path.GetFileName(old) + ": " + ex.Message); return; }
            PcDevices pc;
            if (_loaded.TryGetValue(old, out pc)) { _loaded.Remove(old); _loaded[target] = pc; }
            item.Tag = target;
            BeginInvoke((Action)(() => item.Text = name));   // after the edit box closes, which keeps the old text
            Log(string.Format("이름 바꿈: {0} -> {1}", Path.GetFileName(old), name));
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
            if (!Directory.Exists(dir)) { Log("폴더가 없습니다: " + dir); return; }
            DriverService.RememberListFolder(dir);
            UseWaitCursor = true;
            var lines = new List<string>();
            var loaded = await Task.Run(() =>
            {
                var d = new Dictionary<string, PcDevices>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in DriverService.DeviceListFiles(dir))
                    try { d[f] = DriverService.LoadDeviceList(f); }
                    catch (Exception ex) { d[f] = null; lines.Add("읽지 못함 " + Path.GetFileName(f) + ": " + ex.Message); }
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
                    Path.GetFileName(kv.Key),
                    pc == null ? "(읽지 못함)" : names.Length == 1 ? names[0] : string.Format("{0}대: {1}", names.Length, string.Join(", ", names)),
                    pc == null ? "" : pc.Os.ToString(), pc == null ? "" : pc.Profile ?? "", pc == null ? "" : pc.Devices.Count.ToString(CultureInfo.InvariantCulture),
                    File.GetLastWriteTime(kv.Key).ToString("yyyy-MM-dd HH:mm"),
                }) { Tag = kv.Key });
            }
            _files.EndUpdate();
            ShowDevices();
            foreach (var l in lines) Log(l);
            Log(string.Format("{0}: 목록 {1}개", dir, loaded.Count));
        }

        // The devices of the selected lists (several: each device once per list).
        void ShowDevices()
        {
            _devices.SetDevices(Selected().Select(f => { PcDevices pc; return _loaded.TryGetValue(f, out pc) ? pc : null; })
                                          .Where(pc => pc != null).SelectMany(pc => pc.Devices));
        }

        void Delete()
        {
            var files = Selected();
            if (files.Length == 0) return;
            if (MessageBox.Show(this, string.Format("장치 목록 {0}개를 삭제할까요?\r\n\r\n{1}", files.Length, string.Join("\r\n", files.Take(10).Select(Path.GetFileName)) + (files.Length > 10 ? "\r\n..." : "")),
                                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            foreach (var f in files)
                try { File.Delete(f); Log("삭제: " + Path.GetFileName(f)); }
                catch (Exception ex) { Log("삭제하지 못함 " + Path.GetFileName(f) + ": " + ex.Message); }
            Reload();
        }

        async void Merge()
        {
            var files = Selected();
            if (files.Length == 0) { Log("병합할 목록을 고르세요."); return; }
            var outDir = Path.Combine(Path.GetDirectoryName(files[0]), "merged");
            var lines = new List<string>();
            try
            {
                int read = await Task.Run(() => DriverService.MergeListFiles(files, outDir, lines.Add));
                foreach (var l in lines) Log(l);
                Log(string.Format("목록 {0}개를 병합해 {1}에 저장했습니다.", read, outDir));
            }
            catch (Exception ex) { Log("병합하지 못했습니다: " + ex.Message); }
        }

        void Pick()
        {
            var files = Selected();
            if (files.Length == 0) { Log("드라이버를 고를 목록을 고르세요."); return; }
            _openPack().PickWhenLoaded(files);
        }
    }

    // Devices as Device Manager shows them: a header per class that folds (click, Enter, ←/→),
    // then its devices by name. Classes start folded; opened ones stay open when the devices change.
    sealed class DeviceTree : ListView
    {
        const string Title = "장치 종류 / 장치";
        readonly HashSet<string> _opened = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        List<DeviceInfo> _all = new List<DeviceInfo>();
        Font _bold;

        public DeviceTree(float k)
        {
            Dark.DrawHeader(this);
            ListsForm.Columns(this, k, Title, 300, "드라이버 INF", 110, "날짜", 80, "버전", 110, "오류", 40, "하드웨어 ID", 360);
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
                            "      " + (d.Name ?? d.DeviceId), d.DriverInf ?? "(없음)",
                            d.DriverDate == DateTime.MinValue ? "" : d.DriverDate.ToString("yyyy-MM-dd"), d.DriverVersion == null ? "" : d.DriverVersion.ToString(),
                            d.ErrorCode == 0 ? "" : d.ErrorCode.ToString(CultureInfo.InvariantCulture), d.HardwareIds.FirstOrDefault() ?? "",
                        }));
            }
            EndUpdate();
            if (Items.Count > 0) TopItem = Items[Math.Min(top, Items.Count - 1)];
            Columns[0].Text = anyGuessed ? Title + " (종류 정보 없는 목록은 ID로 추정)" : Title;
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
