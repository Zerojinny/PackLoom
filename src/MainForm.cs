using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    static class GuiProgram
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args.Length > 0 ? args[0] : ""));
        }
    }

    // Thin UI over DriverService: every action runs off the UI thread and reports to the log.
    sealed class MainForm : Form
    {
        readonly TextBox _source = new TextBox();
        readonly Button _browseFolder = new Button(), _browseFile = new Button();
        readonly CheckBox _all = new CheckBox();
        readonly Button _preview = new Button(), _install = new Button(), _elevate = new Button();
        readonly CheckBox _problemOnly = new CheckBox();
        readonly Button _rescan = new Button();
        readonly ListView _devices = new ListView();
        readonly TextBox _log = new TextBox();
        readonly ToolStripStatusLabel _status = new ToolStripStatusLabel();
        readonly ToolStripProgressBar _progress = new ToolStripProgressBar();
        readonly bool _admin = DriverService.IsAdmin();
        List<DeviceInfo> _scan = new List<DeviceInfo>();
        readonly Dictionary<DeviceInfo, DriverChoice> _choices = new Dictionary<DeviceInfo, DriverChoice>();

        public MainForm(string initialSource)
        {
            Text = "drvinst - 드라이버 설치" + (_admin ? " (관리자)" : "");
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(960 * k), (int)(640 * k));
            MinimumSize = new Size((int)(640 * k), (int)(420 * k));
            StartPosition = FormStartPosition.CenterScreen;

            // Row 1: source path + browse buttons.
            var sourceRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4 };
            sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sourceRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sourceRow.Controls.Add(new Label { Text = "드라이버 소스:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _source.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _source.Text = initialSource;
            sourceRow.Controls.Add(_source, 1, 0);
            Setup(_browseFolder, "폴더...", BrowseFolder);
            Setup(_browseFile, "파일...", BrowseFile);
            sourceRow.Controls.Add(_browseFolder, 2, 0);
            sourceRow.Controls.Add(_browseFile, 3, 0);

            // Row 2: actions.
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            _all.Text = "전체 추출 (/all)";
            _all.AutoSize = true;
            _all.Margin = new Padding(3, 7, 12, 3);
            Setup(_preview, "미리보기 (설치 안 함)", Preview);
            Setup(_install, "설치", Install);
            Setup(_elevate, "관리자로 다시 실행", Elevate);
            _elevate.Visible = !_admin;
            _problemOnly.Text = "문제 장치만";
            _problemOnly.AutoSize = true;
            _problemOnly.Margin = new Padding(24, 7, 3, 3);
            _problemOnly.CheckedChanged += delegate { FillDevices(); };
            Setup(_rescan, "장치 다시 검색", Rescan);
            actions.Controls.AddRange(new Control[] { _all, _preview, _install, _elevate, _problemOnly, _rescan });

            // Body: device list above, log below.
            _devices.Dock = DockStyle.Fill;
            _devices.View = View.Details;
            _devices.FullRowSelect = true;
            _devices.HideSelection = false;
            _devices.Columns.Add("장치", (int)(280 * k));
            _devices.Columns.Add("상태", (int)(120 * k));
            _devices.Columns.Add("선택한 드라이버 (미리보기 후)", (int)(360 * k));
            _devices.Columns.Add("하드웨어 ID", (int)(420 * k));
            _devices.KeyDown += CopySelectedDevices;

            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.WordWrap = false;
            _log.Font = new Font("Consolas", Font.SizeInPoints);
            _log.BackColor = SystemColors.Window;

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
            split.Panel1.Controls.Add(_devices);
            split.Panel2.Controls.Add(_log);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(6) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(sourceRow, 0, 0);
            root.Controls.Add(actions, 0, 1);
            root.Controls.Add(split, 0, 2);

            var statusStrip = new StatusStrip();
            _status.Spring = true;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _progress.Style = ProgressBarStyle.Marquee;
            _progress.Visible = false;
            statusStrip.Items.AddRange(new ToolStripItem[] { _status, _progress });

            Controls.Add(root);
            Controls.Add(statusStrip);

            // Drop a folder or archive anywhere on the window to use it as the source.
            foreach (var c in new Control[] { this, _source, _devices, _log })
            {
                c.AllowDrop = true;
                c.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                c.DragDrop += (s, e) =>
                {
                    var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (paths != null && paths.Length > 0) _source.Text = paths[0];
                };
            }

            Shown += delegate
            {
                split.SplitterDistance = split.Height * 3 / 5;
                if (!_admin) Log("관리자 권한이 아닙니다. 검색과 미리보기는 되지만, 설치하려면 '관리자로 다시 실행'을 누르세요.");
                Rescan();
            };
            SetBusy(false, "");
        }

        static void Setup(Button b, string text, Action onClick)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Click += delegate { onClick(); };
        }

        // ---- actions ----

        async void Rescan()
        {
            SetBusy(true, "장치 검색 중...");
            try
            {
                _scan = await Task.Run(() => DriverService.Scan());
                _choices.Clear();   // drivers may have changed; preview again to re-decide
                FillDevices();
                int problems = _scan.Count(d => d.HasProblem);
                SetBusy(false, string.Format("장치 {0}개, 문제 장치 {1}개", _scan.Count, problems));
            }
            catch (Exception ex)
            {
                Log("장치 검색 실패: " + ex.Message);
                SetBusy(false, "장치 검색 실패");
            }
        }

        async void Preview()
        {
            string src = SourceOrComplain();
            if (src == null) return;
            SetBusy(true, "매칭되는 드라이버 찾는 중...");
            try
            {
                var present = PresentIds();
                bool anyInf = false;
                int matching = 0;
                var choices = await Task.Run(() =>
                {
                    bool a;
                    var h = DriverService.ListMatchingInfs(src, present, out a);
                    anyInf = a;
                    matching = h.Count;
                    return DriverService.ChooseDrivers(present.Devices, h);
                });
                Log(string.Format("[미리보기] {0}  (기준: {1})", src, present.Os));
                foreach (var c in choices.OrderBy(c => !c.Install).ThenBy(c => c.Inf.Path))
                    Log(string.Format("  {0} {1}\r\n      ← {2}: {3}", c.Install ? "설치" : "유지", c.Inf, c.Device.Name.Trim(), c.Reason));
                int infs = choices.Where(c => c.Install).Select(c => c.Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                string summary = !anyInf ? "이 소스에 .inf가 없습니다"
                               : choices.Count == 0 ? "이 PC 하드웨어에 맞는 드라이버가 없습니다"
                               : string.Format("설치할 INF {0}개 (장치 {1}개), 지금 드라이버 유지 장치 {2}개, 소스에서 맞는 INF {3}개",
                                               infs, choices.Count(c => c.Install), choices.Count(c => !c.Install), matching);
                Log("  → " + summary);
                _choices.Clear();
                foreach (var c in choices) _choices[c.Device] = c;
                FillDevices();
                SetBusy(false, summary);
            }
            catch (Exception ex)
            {
                Log("미리보기 실패: " + ex.Message);
                SetBusy(false, "미리보기 실패");
            }
        }

        async void Install()
        {
            string src = SourceOrComplain();
            if (src == null) return;
            bool all = _all.Checked;
            if (MessageBox.Show(this,
                    string.Format("다음 소스에서 이 PC에 맞는 드라이버를 설치합니다.\n\n{0}{1}\n\n계속할까요?",
                                  src, all ? "\n(전체 추출)" : ""),
                    "드라이버 설치", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SetBusy(true, "설치 중... (큰 드라이버 팩은 몇 분 걸릴 수 있습니다)");
            Log(string.Format("[설치] {0}{1}", src, all ? " (/all)" : ""));
            int rc;
            string output = "";
            try
            {
                rc = await Task.Run(() =>
                {
                    string o;
                    int r = DriverService.InstallFrom(src, all, out o);
                    output = o;
                    return r;
                });
            }
            catch (Exception ex)
            {
                Log("설치 실패: " + ex.Message);
                SetBusy(false, "설치 실패");
                return;
            }
            Log(output.TrimEnd());
            string result = Describe(rc);
            Log("  → " + result);
            SetBusy(false, result);
            Rescan(); // show which problem devices got fixed
        }

        void Elevate()
        {
            // A trailing '\' would escape the closing quote ("D:\" -> D:"), so end it with '.'.
            string src = _source.Text.Trim().Trim('"');
            if (src.EndsWith("\\")) src += ".";
            try
            {
                var psi = new ProcessStartInfo(Application.ExecutablePath)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    Arguments = src.Length > 0 ? "\"" + src + "\"" : ""
                };
                Process.Start(psi);
                Close();
            }
            catch (Win32Exception)
            {
                Log("관리자 권한 요청이 취소되었습니다.");
            }
        }

        void BrowseFolder()
        {
            using (var dlg = new FolderBrowserDialog { Description = "드라이버(.inf)가 들어 있는 폴더를 고르세요" })
                if (dlg.ShowDialog(this) == DialogResult.OK) _source.Text = dlg.SelectedPath;
        }

        void BrowseFile()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "드라이버 팩 파일",
                Filter = "드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim|모든 파일 (*.*)|*.*"
            })
                if (dlg.ShowDialog(this) == DialogResult.OK) _source.Text = dlg.FileName;
        }

        // Ctrl+C on the device list copies name + all hardware IDs (handy for checking INFs).
        void CopySelectedDevices(object sender, KeyEventArgs e)
        {
            if (!(e.Control && e.KeyCode == Keys.C) || _devices.SelectedItems.Count == 0) return;
            var lines = _devices.SelectedItems.Cast<ListViewItem>()
                .Select(i => (DeviceInfo)i.Tag)
                .Select(d => d.Name + "\r\n  " + string.Join("\r\n  ", d.HardwareIds.Concat(d.CompatibleIds)));
            Clipboard.SetText(string.Join("\r\n", lines));
        }

        // ---- helpers ----

        void FillDevices()
        {
            _devices.BeginUpdate();
            _devices.Items.Clear();
            DriverChoice c;
            foreach (var d in _scan.Where(d => !_problemOnly.Checked || d.HasProblem)
                                   .OrderByDescending(d => d.HasProblem)
                                   .ThenByDescending(d => _choices.TryGetValue(d, out c) && c.Install)
                                   .ThenBy(d => d.Name.Trim()))
            {
                string choice = _choices.TryGetValue(d, out c)
                    ? string.Format("{0}: {1} ({2})", c.Install ? "설치" : "유지", c.Inf.Path, c.Inf.Version) : "";
                var item = new ListViewItem(new[]
                {
                    d.Name.Trim(),
                    Status(d),
                    choice,
                    d.HardwareIds.Length > 0 ? d.HardwareIds[0] : d.DeviceId
                }) { Tag = d };
                if (d.HasProblem) item.ForeColor = Color.Firebrick;
                else if (_choices.TryGetValue(d, out c) && c.Install) item.ForeColor = Color.RoyalBlue;
                _devices.Items.Add(item);
            }
            _devices.EndUpdate();
        }

        // Matching uses the scan already on screen; scan again only if there is none yet.
        HwidSet PresentIds()
        {
            return _scan.Count > 0 ? HwidSet.FromDevices(_scan) : DriverService.PresentHardwareIds();
        }

        string SourceOrComplain()
        {
            string src = _source.Text.Trim().Trim('"');
            if (src.Length == 0 || !DriverService.SourceExists(src))
            {
                MessageBox.Show(this, "드라이버 폴더나 드라이버 팩 파일(.zip/.7z/.wim)을 먼저 고르세요.\n창에 끌어다 놓아도 됩니다.\n"
                                    + "WIM의 다른 이미지는 경로 뒤에 :2 처럼 번호를 붙입니다.",
                                "소스 없음", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            return src;
        }

        void SetBusy(bool busy, string status)
        {
            foreach (var c in new Control[] { _source, _browseFolder, _browseFile, _all, _preview, _rescan, _elevate })
                c.Enabled = !busy;
            _install.Enabled = !busy && _admin;
            _progress.Visible = busy;
            UseWaitCursor = busy;
            _status.Text = status;
        }

        void Log(string text)
        {
            text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            _log.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, text));
        }

        static string Status(DeviceInfo d)
        {
            if (!d.HasProblem) return "정상";
            if (d.ErrorCode == 28) return "드라이버 없음 (28)";
            return string.Format("문제 (코드 {0})", d.ErrorCode);
        }

        static string Describe(int rc)
        {
            if (rc == 0) return "완료";
            if (rc == 3010) return "완료 (재부팅 필요)";
            return string.Format("실패 또는 일부 실패 (pnputil 종료 코드 {0})", rc);
        }
    }
}
