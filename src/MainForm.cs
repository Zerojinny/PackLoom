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
            try { DriverService.LoadSettings(DriverService.SettingsFile); } catch (Exception) { }   // unreadable settings = defaults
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
        readonly CheckBox _showAll = new CheckBox();
        readonly Button _rescan = new Button();
        readonly MenuStrip _menu = new MenuStrip();
        readonly ListView _devices = new ListView();
        readonly TextBox _log = new TextBox();
        readonly ToolStripStatusLabel _status = new ToolStripStatusLabel();
        readonly ToolStripProgressBar _progress = new ToolStripProgressBar();
        readonly bool _admin = DriverService.IsAdmin();
        List<DeviceInfo> _scan = new List<DeviceInfo>();
        readonly Dictionary<DeviceInfo, DriverChoice> _choices = new Dictionary<DeviceInfo, DriverChoice>();
        readonly HashSet<DeviceInfo> _ticked = new HashSet<DeviceInfo>();   // devices whose chosen INF will be installed
        string _previewedSource;   // the source _choices came from
        bool _filling;             // FillDevices sets Checked itself: don't treat that as the user's click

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
            _source.Text = initialSource.Length > 0 ? initialSource : DriverService.LastSource;   // last used source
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
            _install.Tag = Dark.AccentTag;
            Setup(_elevate, "관리자로 다시 실행", Elevate);
            _elevate.Visible = !_admin;
            _showAll.Text = "모든 장치 보기";
            _showAll.AutoSize = true;
            _showAll.Margin = new Padding(24, 7, 3, 3);
            _showAll.CheckedChanged += delegate { FillDevices(); };
            Setup(_rescan, "장치 다시 검색", Rescan);
            actions.Controls.AddRange(new Control[] { _all, _preview, _install, _elevate, _showAll, _rescan });

            // Body: device list above, log below. By default only devices that need a driver
            // are listed; a tick means "install the driver chosen for it".
            _devices.Dock = DockStyle.Fill;
            _devices.View = View.Details;
            _devices.CheckBoxes = true;
            _devices.FullRowSelect = true;
            _devices.HideSelection = false;
            _devices.Columns.Add("장치", (int)(300 * k));
            _devices.Columns.Add("상태", (int)(120 * k));
            _devices.Columns.Add("고른 드라이버", (int)(360 * k));
            _devices.Columns.Add("판단", (int)(200 * k));
            _devices.Columns.Add("하드웨어 ID", (int)(420 * k));
            _devices.KeyDown += CopySelectedDevices;
            Dark.DrawHeader(_devices);
            _devices.ItemCheck += (s, e) =>
            {
                if (_filling) return;
                var d = (DeviceInfo)_devices.Items[e.Index].Tag;
                if (!_choices.ContainsKey(d)) { e.NewValue = CheckState.Unchecked; return; }  // nothing to install for it
                if (e.NewValue == CheckState.Checked) _ticked.Add(d); else _ticked.Remove(d);
                UpdateInstallStatus();
            };

            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.WordWrap = false;
            _log.Font = new Font("Consolas", Font.SizeInPoints);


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


            var indexMenu = new ToolStripMenuItem("색인(&I)");
            indexMenu.DropDownItems.Add("색인 만들기(&B)...", null, delegate { BuildIndex(); });
            _menu.Items.Add(indexMenu);
            var toolsMenu = new ToolStripMenuItem("도구(&T)");
            toolsMenu.DropDownItems.Add("드라이버팩 만들기(&P)...", null, delegate { new PackForm(_source.Text.Trim().Trim('"')).Show(this); });
            toolsMenu.DropDownItems.Add("이 PC 장치 목록 저장(&D)...", null, delegate { SaveDeviceList(); });
            toolsMenu.DropDownItems.Add("저장한 장치 목록 관리(&M)...", null, delegate { new ListsForm(OpenPack).Show(this); });
            _menu.Items.Add(toolsMenu);
            var settingsMenu = new ToolStripMenuItem("설정(&S)");
            settingsMenu.DropDownItems.Add("SDIO 색인 위치(&L)...", null, delegate { EditSdioIndexPlace(); });
            _menu.Items.Add(settingsMenu);
            MainMenuStrip = _menu;

            Controls.Add(root);
            Controls.Add(statusStrip);
            Controls.Add(_menu);
            Dark.Apply(this);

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
                _ticked.Clear();
                _previewedSource = null;
                FillDevices();
                int problems = _scan.Count(d => d.HasProblem);
                SetBusy(false, string.Format("장치 {0}개, 문제 장치 {1}개. '미리보기'를 누르면 드라이버를 설치할 장치가 표시됩니다.", _scan.Count, problems));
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
                var errors = new List<string>();
                var choices = await Task.Run(() =>
                {
                    bool a;
                    var h = DriverService.ListMatchingInfs(src, present, out a, errors);
                    anyInf = a;
                    matching = h.Count;
                    return DriverService.ChooseDrivers(present.Devices, h);
                });
                Log(string.Format("[미리보기] {0}  (기준: {1})", src, present.Os));
                foreach (var e in errors) Log("  건너뜀(읽을 수 없는 팩): " + e);
                foreach (var c in choices.OrderBy(c => !c.Install).ThenBy(c => c.Inf.Path))
                    Log(string.Format("  {0} {1}\r\n      ← {2}: {3}", c.Install ? "설치" : "유지", c.Inf, c.Device.Name.Trim(), c.Reason));
                int infs = choices.Where(c => c.Install).Select(c => c.Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                string summary = !anyInf ? "이 소스에 .inf가 없습니다"
                               : choices.Count == 0 ? "이 PC 하드웨어에 맞는 드라이버가 없습니다"
                               : string.Format("설치할 INF {0}개 (장치 {1}개), 지금 드라이버 유지 장치 {2}개, 소스에서 맞는 INF {3}개",
                                               infs, choices.Count(c => c.Install), choices.Count(c => !c.Install), matching);
                Log("  → " + summary);
                _choices.Clear();
                _ticked.Clear();
                foreach (var c in choices)
                {
                    _choices[c.Device] = c;
                    if (c.Install) _ticked.Add(c.Device);
                }
                _previewedSource = src;
                FillDevices();
                SetBusy(false, summary + (choices.Any(c => c.Install) ? ". 체크한 장치만 설치합니다." : ""));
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
            List<string> infs = null;
            string question;
            if (all)
                question = string.Format("다음 소스의 드라이버를 모두 드라이버 저장소에 넣고 설치합니다(전체 추출).\n\n{0}\n\n계속할까요?", src);
            else
            {
                if (!string.Equals(_previewedSource, src, StringComparison.OrdinalIgnoreCase))
                {   // the ticks belong to a preview of this source: make one first
                    Log("먼저 미리보기로 설치할 장치를 확인합니다. 체크를 확인한 뒤 '설치'를 다시 누르세요.");
                    Preview();
                    return;
                }
                infs = _ticked.Select(d => _choices[d].Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (infs.Count == 0)
                {
                    MessageBox.Show(this, "체크한 장치가 없습니다. 설치할 장치를 체크하세요.", "드라이버 설치",
                                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                question = string.Format("체크한 장치 {0}개에 드라이버(INF {1}개)를 설치합니다.\n\n{2}\n\n계속할까요?",
                                         _ticked.Count, infs.Count, string.Join("\n", infs.Take(15)) + (infs.Count > 15 ? "\n..." : ""));
            }
            if (MessageBox.Show(this, question, "드라이버 설치", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SetBusy(true, "설치 중... (큰 드라이버 팩은 몇 분 걸릴 수 있습니다)");
            Log(string.Format("[설치] {0}{1}", src, all ? " (/all)" : string.Format(" (체크한 장치 {0}개, INF {1}개)", _ticked.Count, infs.Count)));
            int rc;
            string output = "";
            try
            {
                rc = await Task.Run(() =>
                {
                    string o;
                    int r = all ? DriverService.InstallFrom(src, true, out o) : DriverService.InstallSelected(src, infs, out o);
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

        // Save an INF index per pack of a folder or pack file; preview and install then read
        // the index instead of the pack. Only missing or outdated indexes are rebuilt.
        // This PC's devices with an oem*.inf driver or none, for the pack builder's "PC 목록으로 선택".
        // The open driver pack window, or a new one on this window's source.
        PackForm OpenPack()
        {
            var p = Application.OpenForms.OfType<PackForm>().FirstOrDefault();
            if (p == null) { p = new PackForm(_source.Text.Trim().Trim('"')); p.Show(this); }
            p.Activate();
            return p;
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

        async void BuildIndex()
        {
            string src, outDir;
            if (!AskIndexPaths(_source.Text.Trim().Trim('"'), out src, out outDir)) return;
            SetBusy(true, "색인 만드는 중...");
            Log("색인 만들기: " + src + " → " + outDir);
            try
            {
                int failed = await Task.Run(() => DriverService.BuildIndexes(src, outDir,
                    line => BeginInvoke((Action)(() => Log("  " + line)))));
                if (!DriverService.IndexDirs.Contains(outDir, StringComparer.OrdinalIgnoreCase)) DriverService.IndexDirs.Add(outDir);
                SetBusy(false, failed == 0 ? "색인 만들기 완료" : string.Format("색인 만들기 완료 (팩 {0}개 실패, 로그 참고)", failed));
            }
            catch (Exception ex)
            {
                Log("색인 만들기 실패: " + ex.Message);
                SetBusy(false, "색인 만들기 실패");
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
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Padding = new Padding(8) };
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
                    using (var f = new FolderBrowserDialog { Description = "색인할 드라이버 폴더 (안의 .zip/.7z/.wim 모두)", SelectedPath = DriverService.BrowseStart(srcBox.Text) })
                        if (f.ShowDialog(dlg) == DialogResult.OK) srcBox.Text = f.SelectedPath;
                });
                Setup(file, "파일...", () =>
                {
                    using (var f = new OpenFileDialog { Title = "색인할 드라이버 팩", Filter = "드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim", InitialDirectory = DriverService.BrowseStart(srcBox.Text) })
                        if (f.ShowDialog(dlg) == DialogResult.OK) srcBox.Text = f.FileName;
                });
                Setup(outFolder, "폴더...", () =>
                {
                    using (var f = new FolderBrowserDialog { Description = "색인을 저장할 폴더", ShowNewFolderButton = true, SelectedPath = DriverService.BrowseStart(outBox.Text) })
                        if (f.ShowDialog(dlg) == DialogResult.OK) outBox.Text = f.SelectedPath;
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
                var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
                buttons.Controls.AddRange(new Control[] { cancel, ok });
                grid.Controls.Add(buttons, 0, 3);
                grid.SetColumnSpan(buttons, 4);
                dlg.Controls.Add(grid);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, grid.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);

                src = outDir = null;
                while (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    src = srcBox.Text.Trim().Trim('"');
                    outDir = outBox.Text.Trim().Trim('"');
                    if (src.Length > 0 && DriverService.SourceExists(src) && outDir.Length > 0) return true;
                    MessageBox.Show(dlg, "색인할 폴더나 팩 파일, 저장할 폴더를 고르세요.", "색인 만들기", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return false;
            }
        }

        // Where SDIO's indexes\<pack>.bin is looked for; saved to drvinst.ini (the CLI reads it too).
        void EditSdioIndexPlace()
        {
            float k = DeviceDpi / 96f;
            using (var dlg = new Form
            {
                Text = "SDIO 색인 위치", Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(560 * k), 100), ShowInTaskbar = false
            })
            {
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(8), AutoSize = true };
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
                    using (var f = new FolderBrowserDialog { Description = "SDIO 색인(*.bin)이 있는 폴더", SelectedPath = DriverService.BrowseStart(folderBox.Text) })
                        if (f.ShowDialog(dlg) == DialogResult.OK) { folderBox.Text = f.SelectedPath; radios[2].Checked = true; }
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
                var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
                buttons.Controls.AddRange(new Control[] { cancel, ok });
                grid.Controls.Add(buttons, 0, grid.RowCount);
                grid.SetColumnSpan(buttons, 2);
                dlg.Controls.Add(grid);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, grid.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);

                while (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    var place = choices[Array.FindIndex(radios, r => r.Checked)].Item1;
                    string folder = folderBox.Text.Trim().Trim('"');
                    if (place == DriverService.SdioIndexPlace.Folder && !Directory.Exists(folder))
                    {
                        MessageBox.Show(dlg, "SDIO 색인 폴더가 없습니다: " + folder, "SDIO 색인 위치", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            using (var dlg = new FolderBrowserDialog { Description = "드라이버(.inf)가 들어 있는 폴더를 고르세요", SelectedPath = DriverService.BrowseStart(_source.Text) })
                if (dlg.ShowDialog(this) == DialogResult.OK) { _source.Text = dlg.SelectedPath; DriverService.RememberSource(dlg.SelectedPath); }
        }

        void BrowseFile()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "드라이버 팩 파일",
                Filter = "드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim|모든 파일 (*.*)|*.*",
                InitialDirectory = DriverService.BrowseStart(_source.Text)
            })
                if (dlg.ShowDialog(this) == DialogResult.OK) { _source.Text = dlg.FileName; DriverService.RememberSource(dlg.FileName); }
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

        // Default: only devices that need a driver (a recommended install after preview, or a
        // problem device). "모든 장치 보기" lists every device; any one with a chosen INF can be ticked.
        void FillDevices()
        {
            _filling = true;
            _devices.BeginUpdate();
            _devices.Items.Clear();
            DriverChoice c;
            // A ticked device always stays listed, so nothing gets installed out of sight.
            foreach (var d in _scan.Where(d => _showAll.Checked || d.HasProblem || _ticked.Contains(d)
                                               || (_choices.TryGetValue(d, out c) && c.Install))
                                   .OrderByDescending(d => _ticked.Contains(d))
                                   .ThenByDescending(d => d.HasProblem)
                                   .ThenBy(d => d.Name.Trim()))
            {
                bool has = _choices.TryGetValue(d, out c);
                var item = new ListViewItem(new[]
                {
                    d.Name.Trim(),
                    Status(d),
                    has ? string.Format("{0} ({1:yyyy-MM-dd}, {2})", c.Inf.Path, c.Inf.Date, c.Inf.Version)
                        : d.HasProblem && _previewedSource != null ? "소스에 맞는 드라이버 없음" : "",
                    has ? (c.Install ? "설치 권장" : "지금 드라이버 유지 권장") : "",
                    d.HardwareIds.Length > 0 ? d.HardwareIds[0] : d.DeviceId
                }) { Tag = d, Checked = _ticked.Contains(d) };
                if (has) item.ToolTipText = c.Reason;
                if (d.HasProblem) item.ForeColor = Dark.Bad;
                else if (has && c.Install) item.ForeColor = Dark.Info;
                else if (!has) item.ForeColor = Dark.Muted;
                _devices.Items.Add(item);
            }
            _devices.ShowItemToolTips = true;
            _devices.EndUpdate();
            _filling = false;
            UpdateInstallStatus();
        }

        void UpdateInstallStatus()
        {
            _install.Text = "설치";
            if (_previewedSource == null) return;
            int infs = _ticked.Select(d => _choices[d].Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (_ticked.Count > 0) _install.Text = string.Format("설치 ({0})", _ticked.Count);
            _status.Text = string.Format("체크한 장치 {0}개 (INF {1}개)를 설치합니다.{2}", _ticked.Count, infs,
                                         _showAll.Checked ? "" : " 다른 장치는 '모든 장치 보기'에서 고를 수 있습니다.");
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
            DriverService.RememberSource(src);
            return src;
        }

        void SetBusy(bool busy, string status)
        {
            foreach (var c in new Control[] { _source, _browseFolder, _browseFile, _all, _preview, _rescan, _elevate, _menu })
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
