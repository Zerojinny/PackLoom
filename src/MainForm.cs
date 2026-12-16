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
        static void Main(string[] args) { Start(args, false); }

        // Also drvsetup.exe's start (SetupProgram): installOnly leaves out the tools menu.
        internal static void Start(string[] args, bool installOnly)
        {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Dark.AppMode();
            Application.SetCompatibleTextRenderingDefault(false);
            try { DriverService.LoadSettings(DriverService.SettingsFile); } catch (Exception) { }   // unreadable settings = defaults
            // drvsetup.exe only (not driverpack_creator.exe): auto install and reboot, from the ini or /auto /reboot:N.
            bool auto = installOnly && DriverService.AutoInstall;
            int rebootAfter = installOnly ? DriverService.RebootAfter : -1;
            if (installOnly) args = DriverService.TakeAutoArgs(args, ref auto, ref rebootAfter);
            if (installOnly) { Application.Run(new MainForm(args.Length > 0 ? args[0] : "", true) { _autoInstall = auto, _rebootAfter = rebootAfter }); return; }
            // driverpack_creator.exe: the driver pack window is the main one, the install window opens from it
            // (/install: open it at once, as after the install window's 관리자로 다시 실행).
            bool install = args.Contains("/install", StringComparer.OrdinalIgnoreCase);
            args = args.Where(a => !a.Equals("/install", StringComparison.OrdinalIgnoreCase)).ToArray();
            var pack = new PackForm(args.Length > 0 ? args[0] : "") { StartPosition = FormStartPosition.CenterScreen };
            if (install) pack.Shown += delegate { pack.OpenInstall(); };
            Application.Run(pack);
        }
    }

    // Thin UI over DriverService: every action runs off the UI thread and reports to the log.
    // Layout (UI design F): top = source, tools, search; left = which devices (to install,
    // problems, all, by class); center = the devices; right = the selected device (its driver
    // now, the one chosen and why, its IDs) and the log; bottom = status and install.
    sealed class MainForm : Form
    {
        const string NeedKey = "*need", ProblemKey = "*problem", AllKey = "*all";
        readonly TextBox _source = new TextBox();
        readonly Button _browseFolder = new Button(), _browseFile = new Button(), _toolsBtn = new Button();
        readonly ContextMenuStrip _toolsMenu = new ContextMenuStrip();
        readonly TextBox _search = new TextBox();
        readonly TextBox _extract = new TextBox();   // where packs are extracted to install; empty = DriverService.DefaultExtractFolder
        readonly Button _extractBtn = new Button();
        readonly CheckBox _deleteExtracted = new CheckBox { Text = "설치 후 삭제", AutoSize = true, Anchor = AnchorStyles.Left };
        readonly CheckBox _all = new CheckBox();
        readonly Button _preview = new Button(), _install = new Button(), _elevate = new Button();
        readonly Button _rescan = new Button();
        // drvsetup.exe: the source is only shown; it and the other options are changed in 설정, and 고급 shows more columns.
        readonly Button _settingsBtn = new Button(), _advancedBtn = new Button();
        readonly Label _sourceShow = new Label { AutoSize = false, AutoEllipsis = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, TextAlign = ContentAlignment.MiddleLeft };
        bool _advanced;
        int _grownBy;            // how much 고급 widened the window, given back when it is turned off
        readonly ListBox _nav;
        string _navKey = NeedKey;
        bool _navFilling;
        readonly Label _title = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) };
        readonly Label _count = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted, Margin = new Padding(3, 8, 3, 3) };
        readonly ListView _devices = new ListView();
        readonly Label _inName = new Label { AutoSize = true }, _inSub = new Label { AutoSize = true, ForeColor = Dark.Muted },
                       _inNow = new Label { AutoSize = true }, _inDriver = new Label { AutoSize = true }, _inWhy = new Label { AutoSize = true },
                       _inIds = new Label { AutoSize = true, Font = new Font("Consolas", 9f), ForeColor = Dark.Muted };
        readonly TextBox _log = new TextBox();
        readonly Label _status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted };
        readonly ProgressBar _progress = new ProgressBar { Style = ProgressBarStyle.Marquee, Anchor = AnchorStyles.Left };
        readonly bool _admin = DriverService.IsAdmin();
        List<DeviceInfo> _scan = new List<DeviceInfo>();
        readonly Dictionary<DeviceInfo, DriverChoice> _choices = new Dictionary<DeviceInfo, DriverChoice>();
        readonly HashSet<DeviceInfo> _ticked = new HashSet<DeviceInfo>();   // devices whose chosen INF will be installed
        string _previewedSource;   // the source _choices came from
        bool _filling;             // FillDevices sets Checked itself: don't treat that as the user's click
        bool _autoPreview;         // drvsetup.exe: preview the source once the first scan is done
        internal bool _autoInstall;        // drvsetup.exe: then install the ticked devices without asking
        internal int _rebootAfter = -1;    // drvsetup.exe: restart this many seconds after an install that added a driver

        public MainForm(string initialSource, bool installOnly = false)
        {
            Text = "drvinst - 드라이버 설치" + (_admin ? " (관리자)" : "");
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            ClientSize = new Size((int)(1200 * k), (int)(760 * k));
            MinimumSize = new Size((int)(860 * k), (int)(520 * k));
            StartPosition = FormStartPosition.CenterScreen;
            _nav = Dark.NavList(k);

            // Top bar: source path + browse, the tools menu, search.
            _source.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _source.Text = initialSource.Length > 0 ? initialSource : DriverService.LastSource;   // last used source
            Setup(_browseFolder, "폴더...", BrowseFolder);
            Setup(_browseFile, "파일...", BrowseFile);
            Dark.AddMenu(_toolsMenu, "색인 만들기...", BuildIndex);
            Dark.AddMenu(_toolsMenu, "SDIO 색인 위치...", EditSdioIndexPlace);
            _toolsMenu.Items.Add(new ToolStripSeparator());
            Dark.AddMenu(_toolsMenu, "드라이버팩 만들기...", () => OpenPack());
            Dark.AddMenu(_toolsMenu, "드라이버팩 병합...", MergePacks);
            Dark.AddMenu(_toolsMenu, "드라이버 폴더 병합...", MergeFolders);
            Dark.AddMenu(_toolsMenu, "이 PC 장치 목록 저장...", SaveDeviceList);
            Dark.AddMenu(_toolsMenu, "저장한 장치 목록 관리...", () => new ListsForm(OpenPack).Show(this));
            _toolsBtn.Text = "도구 ▾";
            Dark.MenuButton(_toolsBtn, _toolsMenu);
            _search.Width = (int)(200 * k);
            _search.Anchor = AnchorStyles.Left;
            _search.TextChanged += delegate { FillDevices(); };
            var top = Dark.Row(8);
            top.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100);
            top.Controls.Add(Dark.Heading(this, "드라이버 설치", 1), 0, 0);
            top.Controls.Add(new Label { Text = "소스", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted }, 1, 0);
            if (installOnly)
            {
                _sourceShow.Height = _source.PreferredHeight;
                _source.TextChanged += delegate { ShowSource(); };
                ShowSource();
                Setup(_settingsBtn, "설정...", EditSetupSettings);
                top.Controls.Add(_sourceShow, 2, 0);
                top.Controls.Add(_settingsBtn, 3, 0);
            }
            else
            {
                top.Controls.Add(_source, 2, 0);
                top.Controls.Add(_browseFolder, 3, 0);
                top.Controls.Add(_browseFile, 4, 0);
            }
            // Second line: the folder the drivers are extracted to while installing.
            _extract.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _extract.Text = DriverService.ExtractFolder;
            Setup(_extractBtn, "폴더...", () =>
            {
                var picked = Dark.PickFolder(this, "설치할 드라이버를 풀어놓을 폴더 (설치 후 지움)", DriverService.BrowseStart(_extract.Text));
                if (picked != null) _extract.Text = picked;
            });
            if (!installOnly)
            {
                top.Controls.Add(new Label { Text = "풀 폴더", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted }, 1, 1);
                top.Controls.Add(_extract, 2, 1);
                top.Controls.Add(_extractBtn, 3, 1);
            }
            _deleteExtracted.Checked = DriverService.DeleteExtracted;
            _deleteExtracted.CheckedChanged += delegate   // saved at once, so the ini shows it without an install
            {
                DriverService.DeleteExtracted = _deleteExtracted.Checked;
                string msg;
                try { DriverService.SaveSettings(DriverService.SettingsFile); msg = "저장함: 설치 후 삭제 " + (_deleteExtracted.Checked ? "켬" : "끔") + " → " + DriverService.SettingsFile; }
                catch (Exception ex) { msg = "설정을 저장하지 못했습니다(이번 실행에만 적용): " + ex.Message; }
                Log(msg);
                _status.Text = msg;   // drvsetup.exe shows no log
            };
            if (!installOnly)
            {
                top.Controls.Add(_deleteExtracted, 4, 1);
                top.Controls.Add(new Label { Text = "비우면 " + DriverService.DefaultExtractFolder, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted }, 5, 1);
                top.Controls.Add(_toolsBtn, 5, 0);
            }
            _toolsBtn.Visible = !installOnly;   // drvsetup.exe: scan, preview and install only
            _autoPreview = installOnly;
            if (!installOnly)   // drvsetup.exe lists only the few devices to install
            {
                top.Controls.Add(new Label { Text = "찾기", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted, Margin = new Padding(16, 3, 3, 3) }, 6, 0);
                top.Controls.Add(_search, 7, 0);
            }

            // Left: which devices to list.
            _nav.SelectedIndexChanged += delegate
            {
                if (_navFilling) return;
                var item = _nav.SelectedItem as NavItem;
                _navKey = item == null ? NeedKey : item.Key;
                FillDevices();
            };
            Setup(_rescan, "장치 다시 검색", Rescan);
            _rescan.Dock = DockStyle.Fill;
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(8 * k)) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(Dark.Caption("장치"), 0, 0);
            left.Controls.Add(_nav, 0, 1);
            left.Controls.Add(_rescan, 0, 2);

            // Center: the list's title and count, then the devices. By default only devices that
            // need a driver are listed; a tick means "install the driver chosen for it".
            _title.Font = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0), Padding = new Padding(4) };
            bar.Controls.AddRange(new Control[] { _title, _count });
            _devices.Dock = DockStyle.Fill;
            _devices.View = View.Details;
            _devices.CheckBoxes = true;
            _devices.FullRowSelect = true;
            _devices.HideSelection = false;
            _devices.Columns.Add("장치", (int)(280 * k));
            _devices.Columns.Add("상태", (int)(120 * k));
            _devices.Columns.Add("고른 드라이버", (int)(300 * k));
            _devices.Columns.Add("판단", (int)(150 * k));
            _devices.Columns.Add("하드웨어 ID", (int)(360 * k));
            _devices.SmallImageList = new ImageList { ImageSize = new Size(1, Font.Height * 2 + (int)(6 * k)) };   // two-line rows: the name, then the versions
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
            _devices.SelectedIndexChanged += delegate
            {
                ShowInspector(_devices.SelectedItems.Count == 1 ? (DeviceInfo)_devices.SelectedItems[0].Tag : null);
            };
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding((int)(6 * k), 0, (int)(6 * k), (int)(6 * k)) };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            center.Controls.Add(bar, 0, 0);
            center.Controls.Add(_devices, 0, 1);

            // Right: the selected device, then the log.
            _inName.Font = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold);
            int wide = (int)(320 * k);
            foreach (var l in new[] { _inName, _inSub, _inNow, _inDriver, _inWhy, _inIds }) { l.MaximumSize = new Size(wide, 0); l.Margin = new Padding(3, 2, 3, 4); }
            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.WordWrap = false;
            _log.Font = new Font("Consolas", Font.SizeInPoints);
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding((int)(10 * k)) };
            foreach (var c in new Control[] { Dark.Caption("선택한 장치"), _inName, _inSub, Dark.Caption("지금 드라이버"), _inNow, Dark.Caption("고른 드라이버"), _inDriver,
                                              Dark.Caption("왜 이것인가"), _inWhy, Dark.Caption("하드웨어 ID"), _inIds, Dark.Caption("로그") })
            {
                right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                right.Controls.Add(c, 0, right.RowStyles.Count - 1);
            }
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            right.Controls.Add(_log, 0, right.RowStyles.Count - 1);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            // drvsetup.exe: only the devices to install (no class list, details or log), in a smaller window.
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, installOnly ? 0 : 230 * k));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, installOnly ? 0 : 360 * k));
            if (!installOnly) body.Controls.Add(left, 0, 0);
            body.Controls.Add(center, 1, 0);
            if (!installOnly) body.Controls.Add(right, 2, 0);
            if (installOnly)
            {
                // 장치, 상태, 판단 only; 고급 adds 고른 드라이버 and 하드웨어 ID (columns 2 and 4).
                int[] widths = { 300, 110, 0, 170, 0 };
                for (int i = 0; i < widths.Length; i++) _devices.Columns[i].Width = (int)(widths[i] * k);
                _devices.Columns[3].DisplayIndex = 2;
                _devices.ColumnWidthChanging += (s, e) =>
                {   // a hidden column can't be dragged open
                    if (!_advanced && (e.ColumnIndex == 2 || e.ColumnIndex == 4) && e.NewWidth > 0) { e.Cancel = true; e.NewWidth = 0; }
                };
                _devices.Resize += delegate { FitLastColumn(); };
                ClientSize = new Size((int)(700 * k), (int)(520 * k));
                MinimumSize = new Size((int)(560 * k), (int)(380 * k));
            }
            left.BackColor = right.BackColor = Dark.Panel;

            // Bottom bar: status, then preview and install.
            _all.Text = "전체 추출 (/all)";
            _all.AutoSize = true;
            _all.Anchor = AnchorStyles.Left;
            Setup(_preview, "미리보기 (설치 안 함)", Preview);
            Setup(_install, "설치", Install);
            _install.Tag = Dark.AccentTag;
            Setup(_elevate, "관리자로 다시 실행", Elevate);
            _elevate.Visible = !_admin;
            _progress.Size = new Size((int)(120 * k), (int)(14 * k));
            var bottom = Dark.Row(7);
            bottom.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, 100);
            bottom.Controls.Add(_status, 0, 0);
            bottom.Controls.Add(_progress, 1, 0);
            if (installOnly)
            {
                Setup(_advancedBtn, "고급 ▸", ToggleAdvanced);
                bottom.Controls.Add(_advancedBtn, 2, 0);
                _all.Visible = false;   // with 고급
            }
            bottom.Controls.Add(_all, 3, 0);
            bottom.Controls.Add(_preview, 4, 0);
            bottom.Controls.Add(_install, 5, 0);
            bottom.Controls.Add(_elevate, 6, 0);
            _status.MaximumSize = new Size((int)((installOnly ? 300 : 560) * k), 0);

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
            Dark.Apply(_toolsMenu);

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
                if (!_admin) Log("관리자 권한이 아닙니다. 검색과 미리보기는 되지만, 설치하려면 '관리자로 다시 실행'을 누르세요.");
                Rescan();
            };
            SetBusy(false, "");
            ShowInspector(null);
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
                if (_autoPreview)
                {
                    _autoPreview = false;   // only at start, not after each install's rescan
                    string src = _source.Text.Trim().Trim('"');
                    if (src.Length > 0 && DriverService.SourceExists(src)) Preview();
                    else Log("드라이버 소스를 고르고 '미리보기'를 누르면 설치할 드라이버가 표시됩니다.");
                }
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
                if (_autoInstall)
                {
                    _autoInstall = false;   // once, at start
                    if (_ticked.Count == 0) { Log("자동 설치: 설치할 드라이버가 없어 끝냅니다."); Close(); }   // unattended: nothing to wait for
                    else if (!_admin) Log("자동 설치: 관리자 권한이 아니어서 설치하지 않았습니다.");
                    else if (ConfirmAutoInstall()) Install(true);
                    else { Log("자동 설치를 취소했습니다."); _status.Text = "자동 설치를 취소했습니다. 체크를 확인하고 '설치'를 누르면 설치합니다."; }
                }
            }
            catch (Exception ex)
            {
                Log("미리보기 실패: " + ex.Message);
                SetBusy(false, "미리보기 실패");
            }
        }

        void Install() { Install(false); }

        // auto = drvsetup's automatic install: no questions, and the result box is left out when a reboot follows.
        async void Install(bool auto)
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
                    Dark.Message(this, "체크한 장치가 없습니다. 설치할 장치를 체크하세요.", "드라이버 설치",
                                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                question = string.Format("체크한 장치 {0}개에 드라이버(INF {1}개)를 설치합니다.\n\n{2}\n\n계속할까요?",
                                         _ticked.Count, infs.Count, string.Join("\n", infs.Take(15)) + (infs.Count > 15 ? "\n..." : ""));
            }
            if (!UseExtractFolder()) return;
            if (!auto && Dark.Message(this, question, "드라이버 설치", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SetBusy(true, "설치 중... (큰 드라이버 팩은 몇 분 걸릴 수 있습니다)");
            Log(string.Format("[설치] {0}{1}", src, all ? " (/all)" : string.Format(" (체크한 장치 {0}개, INF {1}개)", _ticked.Count, infs.Count)));
            int rc;
            string output = "";
            lock (DriverService.KeptDirs) DriverService.KeptDirs.Clear();
            DriverService.InstalledInfs = 0;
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
            string result = Describe(rc), kept;
            lock (DriverService.KeptDirs) kept = string.Join("\n", DriverService.KeptDirs);
            Log("  → " + result + (kept.Length > 0 ? "\n  풀어놓은 드라이버(남겨 둠): " + kept.Replace("\n", ", ") : ""));
            SetBusy(false, result);
            if (_rebootAfter >= 0 && DriverService.InstalledInfs > 0 && ScheduleReboot(result)) return;
            // The rescan below rewrites the status line, and drvsetup.exe has no log: say it here.
            Dark.Message(this, "설치 결과: " + result + (kept.Length > 0 ? "\n\n풀어놓은 드라이버는 남겨 두었습니다:\n" + kept : ""), "드라이버 설치",
                         MessageBoxButtons.OK, rc == 0 || rc == 3010 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            Rescan(); // show which problem devices got fixed
        }

        // Windows' restart countdown after an install; the box can cancel it (no box, and the window
        // closes, with RebootSilent). False = it didn't start.
        bool ScheduleReboot(string result)
        {
            string o;
            int rc = DriverService.Reboot(_rebootAfter, out o);
            if (rc != 0) { Log("재부팅을 예약하지 못했습니다: " + o.Trim()); return false; }
            Log(string.Format("  → {0}초 뒤 재부팅합니다.", _rebootAfter));
            if (DriverService.RebootSilent) { Close(); return true; }   // ini RebootSilent=1: no box, Windows' countdown goes on
            if (Dark.Message(this, string.Format("설치 결과: {0}\n\n{1}초 뒤 재부팅합니다. 재부팅하지 않으려면 '취소'를 누르세요.", result, _rebootAfter),
                             "드라이버 설치", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.Cancel)
            {
                Log(DriverService.CancelReboot() == 0 ? "  → 재부팅을 취소했습니다." : "  → 재부팅 취소 실패 (이미 시작됨?)");
                Rescan();
            }
            return true;
        }

        // The extract folder typed above: made if missing, then kept in the ini for next time.
        bool UseExtractFolder()
        {
            string dir = _extract.Text.Trim().Trim('"');
            try { if (dir.Length > 0) Directory.CreateDirectory(dir); }
            catch (Exception ex)
            {
                Dark.Message(this, "드라이버를 풀어놓을 폴더를 만들 수 없습니다:\n" + dir + "\n\n" + ex.Message, "드라이버 설치", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (dir == DriverService.ExtractFolder && _deleteExtracted.Checked == DriverService.DeleteExtracted) return true;
            DriverService.ExtractFolder = dir;
            DriverService.DeleteExtracted = _deleteExtracted.Checked;
            try { DriverService.SaveSettings(DriverService.SettingsFile); }
            catch (Exception ex) { Log("설정을 저장하지 못했습니다(이번 실행에만 적용): " + ex.Message); }
            Log("드라이버를 풀어놓을 폴더: " + (dir.Length > 0 ? dir : DriverService.DefaultExtractFolder + " (기본)") + (_deleteExtracted.Checked ? ", 설치 후 삭제" : ", 설치 후 남겨 둠"));
            return true;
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

        // Driver packs into one: the same driver folders once (DriverService.MergePacks).
        void MergePacks()
        {
            using (var dlg = new OpenFileDialog { Title = "병합할 드라이버팩 (2개 이상)", Multiselect = true, Filter = "드라이버 팩 (*.7z;*.zip;*.wim)|*.7z;*.zip;*.wim" })
                if (dlg.ShowDialog(this) == DialogResult.OK) Merge(dlg.FileNames, "팩을");
        }

        // Driver folders into one pack, the same way.
        void MergeFolders()
        {
            var dirs = Dark.PickFolders(this, "병합할 드라이버 폴더 (2개 이상, Ctrl 또는 Shift+클릭)", DriverService.BrowseStart(_source.Text));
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
                    Arguments = (src.Length > 0 ? "\"" + src + "\"" : "") + (Owner != null ? " /install" : "")   // driverpack_creator: back to this window
                };
                Process.Start(psi);
                if (Owner != null) Owner.Close(); else Close();   // driverpack_creator: the pack window too, the new process has its own
            }
            catch (Win32Exception)
            {
                Log("관리자 권한 요청이 취소되었습니다.");
            }
        }

        void ShowSource()
        {
            string src = _source.Text.Trim();
            _sourceShow.Text = src.Length > 0 ? src : "설정에서 드라이버 폴더나 팩 파일을 고르세요";
            _sourceShow.ForeColor = src.Length > 0 ? Dark.Text : Dark.Muted;
        }

        // drvsetup.exe: show or hide 고른 드라이버, 하드웨어 ID and 전체 추출; the window grows or shrinks by those columns.
        void ToggleAdvanced()
        {
            float k = DeviceDpi / 96f;
            _advanced = !_advanced;
            _advancedBtn.Text = _advanced ? "간단히 ◂" : "고급 ▸";
            _all.Visible = _advanced;
            if (!_advanced) _all.Checked = false;   // /all never stays on out of sight
            _devices.Columns[3].Width = (int)(170 * k);   // 판단 filled the row while it was the last column
            _devices.Columns[2].Width = _advanced ? (int)(330 * k) : 0;
            _devices.Columns[4].Width = _advanced ? (int)(200 * k) : 0;
            if (WindowState != FormWindowState.Normal) { _grownBy = 0; return; }
            var screen = Screen.FromControl(this).WorkingArea;
            int before = Width;
            Width = _advanced ? Math.Min(screen.Width, Width + (int)(530 * k)) : Math.Max(MinimumSize.Width, Width - _grownBy);
            if (_advanced) _grownBy = Width - before;
            Left = Math.Max(screen.Left, Math.Min(Left, screen.Right - Width));
            FitLastColumn();
        }

        // drvsetup.exe: the last column shown (판단, or 하드웨어 ID with 고급) takes the rest of the row, no more:
        // the theme only ever widens it, which left a scroll bar once the window settled or 고급 was turned off.
        void FitLastColumn()
        {
            var last = _devices.Columns[_advanced ? 4 : 3];
            int others = _devices.Columns.Cast<ColumnHeader>().Where(c => c != last).Sum(c => c.Width);
            last.Width = Math.Max((int)(120 * DeviceDpi / 96f), _devices.ClientSize.Width - others - (_advanced ? 0 : 2));   // hidden columns still take a pixel
        }

        // drvsetup.exe: the source, the extract folder and the automatic install and restart, saved to the ini.
        void EditSetupSettings()
        {
            float k = DeviceDpi / 96f;
            using (var dlg = new Form
            {
                Text = "설정", Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(620 * k), 100), ShowInTaskbar = false
            })
            {
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Padding = new Padding((int)(12 * k)), AutoSize = true };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                Func<string, Label> label = t => new Label { Text = t, AutoSize = true, Anchor = AnchorStyles.Left };
                Func<string, Label> note = t => new Label { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted };
                Func<string, TextBox> seconds = t => new TextBox { Text = t, Width = (int)(52 * k), TextAlign = HorizontalAlignment.Right };
                var source = new TextBox { Text = _source.Text, Anchor = AnchorStyles.Left | AnchorStyles.Right };
                var extract = new TextBox { Text = _extract.Text, Anchor = AnchorStyles.Left | AnchorStyles.Right };
                var deleteExtracted = new CheckBox { Text = "설치 후 풀어놓은 드라이버 삭제", AutoSize = true, Checked = _deleteExtracted.Checked };
                var autoInstall = new CheckBox { Text = "자동 설치: 시작하면 체크된 장치를 묻지 않고 설치", AutoSize = true, Checked = DriverService.AutoInstall };
                var delay = seconds(DriverService.AutoInstallDelay.ToString());
                var reboot = new CheckBox { Text = "자동 재부팅: 드라이버를 설치하면", AutoSize = true, Checked = DriverService.RebootAfter >= 0 };
                var rebootSec = seconds((DriverService.RebootAfter >= 0 ? DriverService.RebootAfter : 60).ToString());
                var notice = new CheckBox { Text = "재부팅 알림 창 표시 (재부팅을 취소할 수 있음)", AutoSize = true, Checked = !DriverService.RebootSilent };
                Button folder = new Button(), file = new Button(), extractBtn = new Button(), ok = new Button(), cancel = new Button();
                Setup(folder, "폴더...", () =>
                {
                    var picked = Dark.PickFolder(dlg, "드라이버(.inf)가 들어 있는 폴더를 고르세요", DriverService.BrowseStart(source.Text));
                    if (picked != null) source.Text = picked;
                });
                Setup(file, "파일...", () =>
                {
                    using (var pick = new OpenFileDialog
                    {
                        Title = "드라이버 팩 파일", Filter = "드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim|모든 파일 (*.*)|*.*",
                        InitialDirectory = DriverService.BrowseStart(source.Text)
                    })
                        if (pick.ShowDialog(dlg) == DialogResult.OK) source.Text = pick.FileName;
                });
                Setup(extractBtn, "폴더...", () =>
                {
                    var picked = Dark.PickFolder(dlg, "설치할 드라이버를 풀어놓을 폴더", DriverService.BrowseStart(extract.Text));
                    if (picked != null) extract.Text = picked;
                });
                Setup(ok, "확인", () => { });
                Setup(cancel, "취소", () => { });
                ok.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;
                Action enable = () => { delay.Enabled = autoInstall.Checked; rebootSec.Enabled = notice.Enabled = reboot.Checked; };
                autoInstall.CheckedChanged += delegate { enable(); };
                reboot.CheckedChanged += delegate { enable(); };
                enable();

                Func<Control[], FlowLayoutPanel> line = cs =>
                {
                    var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
                    f.Controls.AddRange(cs);
                    return f;
                };
                Action<Control, int> wide = (c, indent) =>
                {
                    c.Margin = new Padding((int)(indent * k), c.Margin.Top, c.Margin.Right, c.Margin.Bottom);
                    grid.Controls.Add(c, 0, grid.RowCount);
                    grid.SetColumnSpan(c, 4);
                    grid.RowCount++;
                };
                grid.Controls.Add(label("소스"), 0, 0);
                grid.Controls.Add(source, 1, 0);
                grid.Controls.Add(folder, 2, 0);
                grid.Controls.Add(file, 3, 0);
                grid.Controls.Add(label("풀 폴더"), 0, 1);
                grid.Controls.Add(extract, 1, 1);
                grid.Controls.Add(extractBtn, 2, 1);
                grid.RowCount = 2;
                wide(note("풀 폴더를 비우면 " + DriverService.DefaultExtractFolder), 0);
                wide(deleteExtracted, 0);
                wide(autoInstall, 0);
                wide(line(new Control[] { label("설치 전"), delay, label("초 동안 취소할 수 있게 기다림 (0 = 바로 설치)") }), 20);
                wide(line(new Control[] { reboot, rebootSec, label("초 뒤 재부팅") }), 0);
                wide(notice, 20);
                wide(note("자동 설치는 다음에 drvsetup을 실행할 때부터 적용됩니다."), 0);
                var buttons = Dark.ButtonBar(k, ok, cancel);
                dlg.Controls.Add(grid);
                dlg.Controls.Add(buttons);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, grid.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height + buttons.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);

                while (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    string src = source.Text.Trim().Trim('"'), dir = extract.Text.Trim().Trim('"');
                    int wait = 0, rebootAfter = -1;
                    string problem = src.Length > 0 && !DriverService.SourceExists(src) ? "소스가 없습니다: " + src
                                   : !int.TryParse(delay.Text.Trim(), out wait) || wait < 0 ? "설치 전 기다릴 시간은 0 이상의 초로 적으세요."
                                   : reboot.Checked && (!int.TryParse(rebootSec.Text.Trim(), out rebootAfter) || rebootAfter < 0) ? "재부팅까지의 시간은 0 이상의 초로 적으세요."
                                   : null;
                    if (problem == null && dir.Length > 0)
                        try { Directory.CreateDirectory(dir); }
                        catch (Exception ex) { problem = "드라이버를 풀어놓을 폴더를 만들 수 없습니다:\n" + dir + "\n\n" + ex.Message; }
                    if (problem != null) { Dark.Message(dlg, problem, "설정", MessageBoxButtons.OK, MessageBoxIcon.Information); continue; }

                    bool newSource = !string.Equals(src, _source.Text.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
                    _source.Text = src;
                    if (src.Length > 0) DriverService.LastSource = src;
                    _extract.Text = DriverService.ExtractFolder = dir;
                    DriverService.DeleteExtracted = deleteExtracted.Checked;
                    _deleteExtracted.Checked = deleteExtracted.Checked;
                    DriverService.AutoInstall = autoInstall.Checked;
                    DriverService.AutoInstallDelay = wait;
                    DriverService.RebootAfter = reboot.Checked ? rebootAfter : -1;
                    DriverService.RebootSilent = !notice.Checked;
                    _rebootAfter = DriverService.RebootAfter;   // for this run's install too
                    string msg;
                    try { DriverService.SaveSettings(DriverService.SettingsFile); msg = "설정을 저장했습니다 → " + DriverService.SettingsFile; }
                    catch (Exception ex) { msg = "설정을 저장하지 못했습니다(이번 실행에만 적용): " + ex.Message; }
                    Log(msg);
                    _status.Text = msg;   // drvsetup.exe shows no log
                    if (newSource && src.Length > 0) Preview();
                    return;
                }
            }
        }

        // drvsetup.exe: AutoInstallDelay seconds to cancel the automatic install (0 = no wait). True = install.
        bool ConfirmAutoInstall()
        {
            int left = DriverService.AutoInstallDelay;
            if (left <= 0) return true;
            float k = DeviceDpi / 96f;
            using (var dlg = new Form
            {
                Text = "자동 설치", Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(440 * k), 100), ShowInTaskbar = false
            })
            using (var timer = new System.Windows.Forms.Timer { Interval = 1000 })
            {
                var text = new Label { AutoSize = true, MaximumSize = new Size((int)(410 * k), 0), Margin = new Padding((int)(14 * k)) };
                Func<string> say = () => string.Format("체크한 장치 {0}개에 {1}초 뒤 드라이버를 설치합니다.\n설치하지 않으려면 '취소'를 누르세요.", _ticked.Count, left);
                text.Text = say();
                Button now = new Button(), cancel = new Button();
                Setup(now, "지금 설치", () => { });
                Setup(cancel, "취소", () => { });
                now.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                dlg.AcceptButton = now;
                dlg.CancelButton = cancel;
                timer.Tick += delegate
                {
                    if (--left > 0) { text.Text = say(); return; }
                    timer.Stop();
                    dlg.DialogResult = DialogResult.OK;
                };
                var body = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
                body.Controls.Add(text);
                var buttons = Dark.ButtonBar(k, now, cancel);
                dlg.Controls.Add(body);
                dlg.Controls.Add(buttons);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, body.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height + buttons.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);
                dlg.Shown += delegate { timer.Start(); };
                return dlg.ShowDialog(this) == DialogResult.OK;
            }
        }

        void BrowseFolder()
        {
            var picked = Dark.PickFolder(this, "드라이버(.inf)가 들어 있는 폴더를 고르세요", DriverService.BrowseStart(_source.Text));
            if (picked != null) { _source.Text = picked; DriverService.RememberSource(picked); }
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

        // Left list "설치할 장치" (default): devices that need a driver (a recommended install after
        // preview, a problem device, a ticked one). Others: problems, every device, one class.
        bool Needed(DeviceInfo d)
        {
            DriverChoice c;
            return d.HasProblem || _ticked.Contains(d) || (_choices.TryGetValue(d, out c) && c.Install);
        }

        static string ClassOf(DeviceInfo d) { bool guessed; return DriverService.DeviceClass(d, out guessed); }

        void RefreshNav()
        {
            var items = new List<NavItem>
            {
                new NavItem { Key = NeedKey, Text = "설치할 장치", Count = _scan.Count(Needed).ToString() },
                new NavItem { Key = ProblemKey, Text = "문제 장치", Count = _scan.Count(d => d.HasProblem).ToString(), Warn = _scan.Any(d => d.HasProblem) },
                new NavItem { Key = AllKey, Text = "모든 장치", Count = _scan.Count.ToString() },
            };
            items.AddRange(_scan.GroupBy(ClassOf, StringComparer.CurrentCultureIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
                                .Select(g => new NavItem { Key = g.Key, Text = g.Key, Count = g.Count().ToString(), Warn = g.Any(d => d.HasProblem) }));
            int at = items.FindIndex(i => i.Key == _navKey);
            if (at < 0) { at = 0; _navKey = NeedKey; }
            _navFilling = true;
            _nav.BeginUpdate();
            _nav.Items.Clear();
            _nav.Items.AddRange(items.ToArray());
            _nav.SelectedIndex = at;
            _nav.EndUpdate();
            _navFilling = false;
        }

        // In "설치할 장치" a ticked device always stays listed, so nothing gets installed out of sight;
        // the search looks at names and hardware IDs.
        void FillDevices()
        {
            RefreshNav();
            var nav = (NavItem)_nav.SelectedItem;
            string q = _search.Text.Trim();
            Func<DeviceInfo, bool> shown = _navKey == NeedKey ? Needed : _navKey == ProblemKey ? (Func<DeviceInfo, bool>)(d => d.HasProblem)
                                         : _navKey == AllKey ? (Func<DeviceInfo, bool>)(d => true) : d => string.Equals(ClassOf(d), _navKey, StringComparison.CurrentCultureIgnoreCase);
            _filling = true;
            _devices.BeginUpdate();
            _devices.Items.Clear();
            DriverChoice c;
            foreach (var d in _scan.Where(d => shown(d) && (q.Length == 0 || d.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                                                            || d.HardwareIds.Any(h => h.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)))
                                   .OrderByDescending(d => _ticked.Contains(d))
                                   .ThenByDescending(d => d.HasProblem)
                                   .ThenBy(d => d.Name.Trim()))
            {
                bool has = _choices.TryGetValue(d, out c);
                var item = new ListViewItem(new[]
                {
                    d.Name.Trim() + (has ? "\n" + c.Inf.Path.Substring(c.Inf.Path.LastIndexOfAny(new[] { '/', '\\', '|' }) + 1) + " · "   // "pack.7z|dir/x.inf" -> x.inf
                                         + (d.DriverInf != null && d.DriverVersion != null ? d.DriverVersion + " → " : "") + c.Inf.Version : ""),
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
            _title.Text = nav.Text;
            _count.Text = string.Format("{0}개", _devices.Items.Count);
            ShowInspector(null);
            UpdateInstallStatus();
        }

        // The selected device: its driver now, the one chosen from the source and why, its IDs.
        void ShowInspector(DeviceInfo d)
        {
            if (d == null)
            {
                _inName.Text = "장치를 고르세요";
                _inSub.Text = _inNow.Text = _inDriver.Text = _inWhy.Text = _inIds.Text = "";
                return;
            }
            DriverChoice c;
            bool has = _choices.TryGetValue(d, out c);
            _inName.Text = d.Name.Trim();
            _inSub.Text = Status(d) + " · " + ClassOf(d);
            _inNow.Text = d.DriverInf == null ? "없음"
                        : d.DriverInf + (d.DriverDate == DateTime.MinValue ? "" : string.Format("\n{0:yyyy-MM-dd} · {1}", d.DriverDate, d.DriverVersion));
            _inDriver.Text = has ? string.Format("{0}\n{1:yyyy-MM-dd} · {2}", c.Inf.Path, c.Inf.Date, c.Inf.Version)
                           : _previewedSource == null ? "미리보기를 누르면 소스에서 고릅니다" : "소스에 맞는 드라이버 없음";
            _inWhy.Text = has ? (c.Install ? "설치 권장: " : "지금 드라이버 유지 권장: ") + c.Reason : "";
            _inWhy.ForeColor = has && c.Install ? Dark.Info : Dark.Text;
            var ids = d.HardwareIds.Concat(d.CompatibleIds).ToList();
            _inIds.Text = string.Join("\n", ids.Take(8)) + (ids.Count > 8 ? string.Format("\n... 외 {0}개 (Ctrl+C로 모두 복사)", ids.Count - 8) : "");
        }

        void UpdateInstallStatus()
        {
            _install.Text = "설치";
            if (_previewedSource == null) return;
            int infs = _ticked.Select(d => _choices[d].Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (_ticked.Count > 0) _install.Text = string.Format("설치 ({0})", _ticked.Count);
            _status.Text = string.Format("체크한 장치 {0}개 (INF {1}개)를 설치합니다.{2}", _ticked.Count, infs,
                                         _navKey == AllKey ? "" : " 다른 장치는 왼쪽 '모든 장치'에서 고를 수 있습니다.");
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
                Dark.Message(this, "드라이버 폴더나 드라이버 팩 파일(.zip/.7z/.wim)을 먼저 고르세요.\n창에 끌어다 놓아도 됩니다.\n"
                                    + "WIM의 다른 이미지는 경로 뒤에 :2 처럼 번호를 붙입니다.",
                                "소스 없음", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            DriverService.RememberSource(src);
            return src;
        }

        void SetBusy(bool busy, string status)
        {
            foreach (var c in new Control[] { _source, _browseFolder, _browseFile, _all, _preview, _rescan, _elevate, _toolsBtn, _extract, _extractBtn, _deleteExtracted, _settingsBtn })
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
