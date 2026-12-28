using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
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
            Application.SetCompatibleTextRenderingDefault(false);
            try { DriverService.LoadSettings(DriverService.SettingsFile); } catch (Exception) { }   // unreadable settings = defaults
            Dark.Use(DriverService.LightTheme);
            Dark.AppMode();
            // drvsetup.exe only (not driverpack_creator.exe): auto install and reboot, from the ini or /auto /reboot:N.
            bool auto = installOnly && DriverService.AutoInstall;
            int rebootAfter = installOnly ? DriverService.RebootAfter : -1;
            if (installOnly) args = DriverService.TakeAutoArgs(args, ref auto, ref rebootAfter);
            if (installOnly)
            {
                var setup = new MainForm(args.Length > 0 ? args[0] : "", true) { _autoInstall = auto, _rebootAfter = rebootAfter };
                if (DriverService.AutoExit)
                {
                    setup.StartLogFile();
                    Environment.ExitCode = DriverService.Cancelled;   // unless Finish says otherwise: the window was closed by hand
                    Application.ThreadException += (s, e) => { setup.Log(Lang.T("예기치 않은 오류: ") + e.Exception); Environment.Exit(1); };   // no crash box that waits
                }
                else Application.ThreadException += (s, e) => Unexpected(setup, e.Exception);
                Application.Run(setup);
                return;
            }
            // driverpack_creator.exe: the driver pack window is the main one, the install window opens from it
            // (/install: open it at once, as after the install window's 관리자로 다시 실행).
            bool install = args.Contains("/install", StringComparer.OrdinalIgnoreCase);
            args = args.Where(a => !a.Equals("/install", StringComparison.OrdinalIgnoreCase)).ToArray();
            var pack = new PackForm(args.Length > 0 ? args[0] : DriverService.LastSource) { StartPosition = FormStartPosition.CenterScreen };   // last used source
            if (install) pack.Shown += delegate { pack.OpenInstall(); };
            Application.ThreadException += (s, e) => Unexpected(pack, e.Exception);
            Application.Run(pack);
        }

        static string _lastError;

        // An error nothing caught: in the window it came up in (a dialog's: the window under it), not in .NET's crash box.
        static void Unexpected(Form main, Exception error)
        {
            var f = Form.ActiveForm;
            while (f != null && !(f is MainForm) && !(f is PackForm)) f = f.Owner;
            if (f == null || f.IsDisposed) f = main;
            if (f.IsDisposed) return;   // closing
            string text = Lang.T("예기치 않은 오류: ") + error, key = f.GetType().Name + text;
            if (key == _lastError) text = null;   // a timer's or a mouse move's, again and again: one entry in the log
            _lastError = key;
            string status = Lang.T("예기치 않은 오류가 났습니다. 자세한 내용은 로그에 있습니다. 계속 안 되면 프로그램을 다시 시작하세요.");
            if (f is PackForm) ((PackForm)f).ShowError(status, text); else ((MainForm)f).ShowError(status, text);
        }
    }

    // Thin UI over DriverService: every action runs off the UI thread and reports to the log.
    // Layout (UI design F): top = source, tools, search; left = which devices (to install,
    // problems, all, by class); center = the devices; right = the selected device (its driver
    // now, the one chosen and why, its IDs) and the log; bottom = status and install.
    sealed partial class MainForm : Form
    {
        static string T(string ko) { return Lang.T(ko); }

        const string NeedKey = "*need", ProblemKey = "*problem", NoDriverKey = "*nodriver", AllKey = "*all";
        // The source and extract folder are kept in text boxes that are never on the form: the 소스 and
        // 풀 폴더 buttons show them (UI 시안 B, as the pack window), and Install/Elevate read them.
        readonly TextBox _source = new TextBox();
        readonly WbButton _sourceBtn = new WbButton { Prefix = T("소스"), Arrow = true };
        readonly ContextMenuStrip _sourceMenu = new ContextMenuStrip();
        readonly TextBox _search = new TextBox();
        readonly TextBox _extract = new TextBox();   // where packs are extracted to install; empty = DriverService.DefaultExtractFolder
        readonly WbButton _extractBtn = new WbButton { Prefix = T("풀 폴더"), Arrow = true };
        readonly ContextMenuStrip _extractMenu = new ContextMenuStrip();
        readonly ToolStripMenuItem _deleteMenu;
        readonly CheckBox _deleteExtracted = new CheckBox();   // not on the form either: 설치 후 삭제 in the 풀 폴더 menu
        readonly CheckBox _all = new CheckBox();
        readonly WbButton _preview = new WbButton(), _install = new WbButton(WbButton.Look.Accent), _elevate = new WbButton();
        readonly WbButton _rescan = new WbButton();
        // drvsetup.exe: the source is only shown; it and the other options are changed in 설정, and 고급 shows more columns.
        readonly WbButton _settingsBtn = new WbButton(), _advancedBtn = new WbButton(WbButton.Look.Ghost);
        readonly WbButton _themeBtn = new WbButton(WbButton.Look.Icon), _logBtn = new WbButton(WbButton.Look.Ghost);
        readonly ToolTip _tips = new ToolTip();
        readonly Label _sourceShow = new Label { AutoSize = false, AutoEllipsis = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, TextAlign = ContentAlignment.MiddleLeft };
        bool _advanced;
        readonly ListBox _nav;
        string _navKey = NeedKey;
        bool _navFilling;
        readonly Label _title = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        readonly Label _count = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Muted };
        readonly ListView _devices = new ListView();
        Font _classFont;   // the device class rows
        readonly bool _installOnly;   // drvsetup.exe: one-line rows, the INF and the reason in the tooltip
        readonly Label _inKind = new Label { AutoSize = true, Text = T("선택한 장치"), ForeColor = Dark.Muted }, _inName = new Label { AutoSize = true },
                       _inSub = new Label { AutoSize = true, ForeColor = Dark.Muted },
                       _inNow = new Label { AutoSize = true }, _inDriver = new Label { AutoSize = true }, _inWhy = new Label { AutoSize = true },
                       _inIds = new Label { AutoSize = true, ForeColor = Dark.Muted };
        readonly TextBox _log = new TextBox();
        readonly Label _status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Dark.Text2 };
        readonly ProgressBar _progress = new ProgressBar { Style = ProgressBarStyle.Marquee, Anchor = AnchorStyles.Left };
        readonly bool _admin = DriverService.IsAdmin();
        List<DeviceInfo> _scan = new List<DeviceInfo>();
        readonly Dictionary<DeviceInfo, DriverChoice> _choices = new Dictionary<DeviceInfo, DriverChoice>();
        readonly HashSet<DeviceInfo> _ticked = new HashSet<DeviceInfo>();   // devices whose chosen INF will be installed
        string _previewedSource;   // the source _choices came from
        readonly Dictionary<DeviceInfo, InstallProgress> _steps = new Dictionary<DeviceInfo, InstallProgress>();   // the install under way
        readonly HashSet<string> _unpacked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // its INFs whose extracting has begun
        readonly Dictionary<string, int> _tried = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // TriedKey -> exit code, kept over the rescan after an install
        bool _filling;             // FillDevices sets Checked itself: don't treat that as the user's click
        internal bool _autoInstall;        // drvsetup.exe: then install the ticked devices without asking
        readonly HashSet<string> _seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // TriedKey of every driver recommended when an install started: the user ticked or unticked it, so it is not ticked again by itself
        int _doneSoFar, _rcSoFar;          // the install the user started and the ones that followed it by themselves, together
        readonly List<string> _failedSoFar = new List<string>();
        bool _autoRun;                     // the install now running is that automatic one
        bool _installFailed;               // ... and its dot is red
        Dot _dot;
        string _installResult;             // no result box after an install: the rescan after it leads its status line with this
        // An automatic install (/auto, AutoInstall=1) runs unattended: a failure goes to the status line and the log, never a box that waits for a click.
        bool Unattended { get { return _autoInstall || _autoRun; } }
        string _logFile;                   // /auto: the log also goes here, line by line
        internal int _rebootAfter = -1;    // drvsetup.exe: restart this many seconds after an install that added a driver

        // Laid out as the pack window (UI 시안 B): a top bar, the device list on the left, the table,
        // the selected device on the right, the log as a row opened from the bottom bar.
        public MainForm(string initialSource, bool installOnly = false)
        {
            _installOnly = installOnly;
            Text = T("PackLoom - 드라이버 설치") + (_admin ? T(" (관리자)") : "");
            Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 9.75f);   // the mock's 13 px
            float k = DeviceDpi / 96f;
            Func<int, int> px = n => (int)(n * k);
            ClientSize = new Size(px(1240), px(780));
            MinimumSize = new Size(px(880), px(520));
            StartPosition = FormStartPosition.CenterScreen;
            _nav = Wb.NavList(k);
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyData != (Keys.Control | Keys.F) || _simple || UseWaitCursor) return;
                _search.Focus();
                _search.SelectAll();
                e.Handled = e.SuppressKeyPress = true;
            };

            // ---- top bar: title, source, extract folder, search, theme (drvsetup: the source and 설정) ----
            _source.Text = initialSource.Length > 0 ? initialSource : DriverService.LastSource;   // last used source
            if (installOnly && _source.Text.Length == 0) _source.Text = DriverService.DefaultSource();
            _source.TextChanged += delegate { ShowSource(); };
            Dark.AddMenu(_sourceMenu, T("폴더..."), BrowseFolder);
            Dark.AddMenu(_sourceMenu, T("팩 파일..."), BrowseFile);
            Dark.MenuButton(_sourceBtn, _sourceMenu);
            _extract.Text = DriverService.ExtractFolder;
            _extract.TextChanged += delegate { ShowExtract(); };
            Dark.AddMenu(_extractMenu, T("폴더 고르기..."), () =>
            {
                var picked = Dark.PickFolder(this, T("설치할 드라이버를 풀어놓을 폴더 (설치 후 지움)"), DriverService.BrowseStart(_extract.Text));
                if (picked != null) _extract.Text = picked;
            });
            Dark.AddMenu(_extractMenu, string.Format(T("기본 폴더 쓰기 ({0})"), DriverService.DefaultExtractFolder), () => _extract.Text = "");
            _extractMenu.Items.Add(new ToolStripSeparator());
            _deleteMenu = Dark.AddMenu(_extractMenu, T("설치 후 삭제"), () => _deleteExtracted.Checked = !_deleteExtracted.Checked);
            _extractMenu.Opening += delegate { _deleteMenu.Checked = _deleteExtracted.Checked; };
            Dark.MenuButton(_extractBtn, _extractMenu);
            _deleteExtracted.Checked = DriverService.DeleteExtracted;
            _deleteExtracted.CheckedChanged += delegate   // saved at once, so the ini shows it without an install
            {
                DriverService.DeleteExtracted = _deleteExtracted.Checked;
                string msg;
                try { DriverService.SaveSettings(DriverService.SettingsFile); msg = (_deleteExtracted.Checked ? T("저장함: 설치 후 삭제 켬") : T("저장함: 설치 후 삭제 끔")) + " → " + DriverService.SettingsFile; }
                catch (Exception ex) { msg = T("설정을 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message; }
                Log(msg);
                _status.Text = msg;
                ShowExtract();
            };
            _search.AccessibleName = T("찾기");
            _search.HandleCreated += delegate { SendMessage(_search.Handle, 0x1501 /* EM_SETCUEBANNER */, (IntPtr)1, T("장치 이름, 하드웨어 ID")); };
            _search.TextChanged += delegate { FillDevices(); };
            var search = new SearchBox(_search) { Size = new Size(px(240), px(34)) };
            Setup(_settingsBtn, T("설정"), EditSetupSettings);
            Setup(_themeBtn, "", () =>
            {
                Dark.Toggle();
                DriverService.LightTheme = Dark.Light;
                try { DriverService.SaveSettings(DriverService.SettingsFile); }
                catch (Exception ex) { Log(T("테마를 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message); }
                UpdateThemeButton();
            });
            UpdateThemeButton();
            _sourceShow.Font = Wb.Mono(12);
            _sourceShow.Height = px(34);
            var appTitle = new Label { Text = "PackLoom", AutoSize = true, Font = Wb.Ui(this, 15, FontStyle.Bold) };
            var topItems = installOnly ? new Control[] { appTitle, _sourceShow, _rescan, _modeButton, _settingsBtn, _themeBtn }
                                       : new Control[] { appTitle, _sourceBtn, _extractBtn, null, search, _themeBtn };
            var top = Dark.Row(topItems.Length);
            top.ColumnStyles[installOnly ? 1 : 3] = new ColumnStyle(SizeType.Percent, 100);
            for (int i = 0; i < topItems.Length; i++)
            {
                if (topItems[i] == null) continue;
                if (topItems[i] != _sourceShow) topItems[i].Anchor = AnchorStyles.Left;
                topItems[i].Margin = new Padding(i == 0 ? 0 : px(5), 0, i == 0 ? px(13) : px(5), 0);   // 10 px apart, the title 8 more
                top.Controls.Add(topItems[i], i, 0);
            }
            top.Padding = new Padding(px(16), px(10), px(16), px(10));
            Wb.Edges(top, AnchorStyles.Bottom);
            ShowSource();
            ShowExtract();

            // ---- left: which devices to list, then 다시 검색 ----
            _nav.SelectedIndexChanged += delegate
            {
                if (_navFilling) return;
                var item = _nav.SelectedItem as NavItem;
                _navKey = item == null ? NeedKey : item.Key;
                FillDevices();
            };
            Setup(_rescan, T("장치 다시 검색"), Rescan);
            _rescan.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _rescan.Margin = new Padding(0, px(12), 0, 0);
            var navCaption = new Label { Text = T("장치"), AutoSize = true, ForeColor = Dark.Muted, Font = Wb.Ui(this, 11, FontStyle.Bold), Margin = new Padding(px(8), 0, 0, px(8)) };
            _nav.Margin = new Padding(0);
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding(px(10), px(14), px(10), px(12)) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(navCaption, 0, 0);
            left.Controls.Add(_nav, 0, 1);
            if (!installOnly) left.Controls.Add(_rescan, 0, 2); else _rescan.Margin = new Padding(px(4), 0, px(4), 0);
            Wb.Edges(left, AnchorStyles.Right);

            // ---- center: the list's title and count, then the devices. By default only devices that
            // need a driver are listed; a tick means "install the driver chosen for it". ----
            _title.Font = Wb.Ui(this, 14, FontStyle.Bold);
            _title.Margin = new Padding(0, 0, px(8), 0);
            _count.Font = Wb.Ui(this, 12);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0), Padding = new Padding(px(14), px(12), px(14), px(12)) };
            bar.Controls.AddRange(new Control[] { _title, _count });
            Wb.Edges(bar, AnchorStyles.Bottom);
            _devices.Dock = DockStyle.Fill;
            _devices.View = View.Details;
            _devices.CheckBoxes = true;
            _devices.FullRowSelect = true;
            _devices.HideSelection = false;
            // drvsetup.exe sizes its columns itself (고급 opens two); here they keep the mock's shares.
            Wb.Table(_devices, new[] { 4 }, installOnly ? new[] { 1, 4 } : new[] { 2, 4 }, installOnly ? new float[0] : new[] { .27f, .18f, .18f, .20f, .17f }, installOnly ? (Func<ListViewItem, int, Color[]>)SetupPill : null);
            if (!installOnly) _devices.SmallImageList = new ImageList { ImageSize = new Size(1, px(54)) };   // two-line rows: the name, then the INF and versions
            _devices.Columns.Add(T("장치"), px(280));
            _devices.Columns.Add(T("상태"), px(120));
            _devices.Columns.Add(T("고른 드라이버"), px(300));
            _devices.Columns.Add(T("판단"), px(150));
            _devices.Columns.Add(T("하드웨어 ID"), px(360));
            _devices.KeyDown += CopySelectedDevices;
            _devices.ItemCheck += (s, e) =>
            {
                if (_filling) return;
                if (UseWaitCursor) { e.NewValue = e.CurrentValue; return; }   // the ticks are being installed
                var item = _devices.Items[e.Index];
                var d = item.Tag as DeviceInfo;
                if (d == null)
                {   // a class row (Device Manager style) ticks or clears its whole class
                    bool tick = e.NewValue == CheckState.Checked;
                    var all = ClassRows(item).Where(HasChoice).ToList();
                    var rows = tick ? all.Where(i => !DriverService.OnlyByHand((DeviceInfo)i.Tag)).ToList() : all;
                    if (rows.Count == 0)
                    {
                        e.NewValue = CheckState.Unchecked;
                        if (all.Count > 0) _status.Text = DisksByHand;
                        return;
                    }
                    BeginInvoke((Action)(() => { foreach (var i in rows) i.Checked = tick; }));
                    return;
                }
                if (!_choices.ContainsKey(d)) { e.NewValue = CheckState.Unchecked; return; }  // nothing to install for it
                if (e.NewValue == CheckState.Checked) _ticked.Add(d); else _ticked.Remove(d);
                UpdateInstallStatus();
                BeginInvoke((Action)(() => { SyncClassTicks(); Dark.RefreshHeader(_devices); }));   // the class rows' and header's ticks, once the check has changed
            };
            _devices.SelectedIndexChanged += delegate
            {
                ShowInspector(_devices.SelectedItems.Count == 1 ? _devices.SelectedItems[0].Tag as DeviceInfo : null);
            };
            Func<List<ListViewItem>> tickable = () => _devices.Items.Cast<ListViewItem>().Where(i => i.Tag is DeviceInfo && HasChoice(i)).ToList();
            Dark.HeaderCheck(_devices, () => { var l = tickable(); return !l.Any(i => i.Checked) ? 0 : AllTicked(l) ? 1 : 2; });
            _devices.ColumnClick += (s, e) =>
            {
                if (e.Column != 0 || UseWaitCursor) return;
                var l = tickable();
                bool tick = !AllTicked(l);
                if (tick && l.Count > 0 && l.All(i => DriverService.OnlyByHand((DeviceInfo)i.Tag))) _status.Text = DisksByHand;
                foreach (var i in l) if (!tick || !DriverService.OnlyByHand((DeviceInfo)i.Tag)) i.Checked = tick;
            };
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            if (!installOnly) center.Controls.Add(bar, 0, 0);
            center.Controls.Add(_devices, 0, 1);

            // ---- right: the selected device, its driver now, the one chosen and why, its IDs ----
            int wide = px(296);
            _inKind.Font = Wb.Ui(this, 11, FontStyle.Bold);
            _inName.Font = Wb.Ui(this, 16, FontStyle.Bold);
            _inSub.Font = _inIds.Font = Wb.Mono(11);
            _inNow.Font = _inDriver.Font = _inWhy.Font = Wb.Ui(this, 12);
            _inWhy.ForeColor = Dark.Text3;
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0), Padding = new Padding(px(16)), AutoScroll = true };
            foreach (var c in new Control[] { _inKind, _inName, _inSub, Cap(T("지금 드라이버")), _inNow, Cap(T("고른 드라이버")), _inDriver, Cap(T("고른 이유")), _inWhy, Cap(T("하드웨어 ID")), _inIds })
            {
                if (!(c.Tag is string)) { c.MaximumSize = new Size(wide, 0); c.Margin = new Padding(0, 0, 0, px(2)); }
                right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                right.Controls.Add(c, 0, right.RowStyles.Count - 1);
            }
            _inName.Margin = new Padding(0, px(6), 0, px(2));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Wb.Edges(right, AnchorStyles.Left);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            // drvsetup.exe: the setup dashboard supplies its own filters and collapsible inspector.
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, installOnly ? 0 : 240 * k));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, installOnly ? 0 : 340 * k));
            if (!installOnly) body.Controls.Add(left, 0, 0);
            body.Controls.Add(center, 1, 0);
            if (!installOnly) body.Controls.Add(right, 2, 0);
            if (installOnly)
            {
                MinimumSize = new Size(px(780), px(500));
                ClientSize = new Size(Math.Min(px(1120), Screen.PrimaryScreen.WorkingArea.Width - px(24)),
                                      Math.Min(px(760), Screen.PrimaryScreen.WorkingArea.Height - px(48)));
                BuildSetupView(center, body, search, right, px);
            }

            // ---- the log (a 0 px row until 로그 opens it: never hidden, it would lose its window) ----
            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.WordWrap = false;
            _log.Font = new Font("Consolas", 9f);
            _log.Margin = new Padding(0);
            Setup(_logBtn, T("로그 ▸"), () =>
            {
                var rows = ((TableLayoutPanel)_log.Parent).RowStyles;
                bool open = rows[2].Height == 0;
                rows[2] = new RowStyle(SizeType.Absolute, open ? Math.Min(150 * k, ClientSize.Height * .22f) : 0);
                _logBtn.Text = open ? T("로그 ▾") : T("로그 ▸");
                if (open) { _log.SelectionStart = _log.TextLength; _log.ScrollToCaret(); }
            });

            // ---- bottom bar: status dot and line, the log; preview and install ----
            _all.Text = T("전체 추출 (/all)");
            _all.AutoSize = true;
            _all.Font = Wb.Ui(this, 12);
            Setup(_preview, T("드라이버 찾기"), Preview);   // drvsetup.exe has no such button: it finds them after every scan
            Setup(_install, T("설치"), () => { if (NothingLeft()) CloseOrReboot(); else Install(); });
            _all.CheckedChanged += delegate { UpdateInstallButton(); };
            _install.MinimumSize = new Size(px(110), 0);
            Setup(_elevate, T("관리자로 다시 실행"), Elevate);
            _elevate.Visible = !_admin;
            _progress.Size = new Size(px(110), px(6));
            _status.Font = Wb.Ui(this, 13);
            _status.AutoSize = false;
            _status.AutoEllipsis = true;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Height = px(38);
            Setup(_advancedBtn, T("고급 ▸"), ToggleAdvanced);
            if (installOnly) _all.Visible = false;   // with 고급
            var dot = _dot = new Dot { Size = new Size(px(8), px(16)) };
            var bottomItems = new Control[] { dot, _status, _progress, _logBtn, installOnly ? _advancedBtn : null, _all, installOnly ? null : _preview, _install, _elevate };
            var bottom = Dark.Row(bottomItems.Length);
            bottom.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100);
            for (int i = 0; i < bottomItems.Length; i++)
            {
                if (bottomItems[i] == null) continue;
                bottomItems[i].Anchor = AnchorStyles.Left;
                bottomItems[i].Margin = new Padding(i == 0 ? 0 : px(6), 0, px(6), 0);   // 12 px apart
                bottom.Controls.Add(bottomItems[i], i, 0);
            }
            _status.Dock = DockStyle.Fill;
            bottom.Padding = new Padding(px(16), px(10), px(16), px(10));
            Wb.Edges(bottom, AnchorStyles.Top);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = new Padding(0) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));   // the log: 150 px when open
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(top, 0, 0);
            root.Controls.Add(installOnly ? SetupWithSpecs(px) : (Control)body, 0, 1);
            root.Controls.Add(_log, 0, 2);
            root.Controls.Add(bottom, 0, 3);
            Controls.Add(root);
            Dark.Apply(this);
            // The mock's surfaces: bars and the right panel on Panel, the device list and the table on the page color.
            top.BackColor = bottom.BackColor = right.BackColor = Dark.Panel;
            _nav.BackColor = _devices.BackColor = Dark.Back;
            foreach (ToolStrip strip in new ToolStrip[] { _sourceMenu, _extractMenu }) Dark.Apply(strip);

            // Drop a folder or archive anywhere on the window to use it as the source.
            foreach (var c in new Control[] { this, _devices, _log })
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
                if (!_admin) Log(T("관리자 권한이 아닙니다. 장치 검색과 드라이버 찾기는 되지만, 설치하려면 '관리자로 다시 실행'을 누르세요."));
                Rescan();
            };
            SetBusy(false, "");
            ShowInspector(null);
        }

        // A caption of the right panel: 12 px muted, 14 px above (the mock's gap between groups).
        Label Cap(string text)
        {
            float k = DeviceDpi / 96f;
            return new Label { Text = text, AutoSize = true, ForeColor = Dark.Muted, Font = Wb.Ui(this, 12), Margin = new Padding(0, (int)(14 * k), 0, (int)(4 * k)), Tag = Dark.CaptionTag };
        }

        // The sun switches to light, the moon to dark.
        void UpdateThemeButton()
        {
            _themeBtn.Glyph = Dark.Light ? (Action<Graphics, Rectangle, Color>)Wb.Moon : Wb.Sun;
            _themeBtn.Invalidate();
            _themeBtn.AccessibleName = Dark.Light ? T("다크 모드로 바꾸기") : T("라이트 모드로 바꾸기");
            _tips.SetToolTip(_themeBtn, _themeBtn.AccessibleName);
        }

        // The 풀 폴더 button: the folder's name ("기본" when empty), the whole path in the tooltip.
        void ShowExtract()
        {
            string dir = _extract.Text.Trim().Trim('"');
            string name = dir.Length == 0 ? T("기본") : LastName(dir);
            _extractBtn.Text = (name.Length > 0 ? name : dir) + (_deleteExtracted.Checked ? T(" · 설치 후 삭제") : "");
            _tips.SetToolTip(_extractBtn, T("설치할 드라이버를 풀어놓을 폴더: ") + (dir.Length > 0 ? dir : DriverService.DefaultExtractFolder + T(" (기본)")));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, string l);

        static void Setup(Button b, string text, Action onClick)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Click += delegate { onClick(); };
        }

        // ---- actions ----

        async void Rescan()
        {
            string installed = _installResult;   // taken once, so a failed scan doesn't leave it for a later one
            _installResult = null;
            SetBusy(true, T("장치 검색 중..."));
            if (_installOnly) RefreshSpecs();
            try
            {
                _scan = await Task.Run(() => DriverService.Scan());
                if (IsDisposed) return;   // closed meanwhile
                if (_installOnly) ShowGraphics();
                _choices.Clear();   // drivers may have changed; preview again to re-decide
                _ticked.Clear();
                _steps.Clear();
                _previewedSource = null;
                FillDevices();
                int problems = _scan.Count(d => d.HasProblem);
                SetBusy(false, (installed != null ? T("설치 결과: ") + installed + " · " : "")
                               + string.Format(T("장치 {0}개, 문제 장치 {1}개. "), _scan.Count, problems)
                               + (_installOnly ? T("설정에서 드라이버 소스를 고르면 설치할 장치가 표시됩니다.") : T("'드라이버 찾기'를 누르면 드라이버를 설치할 장치가 표시됩니다.")), installed != null && _installFailed);
                if (_installOnly)
                {   // no 드라이버 찾기 button here: find the drivers after every scan (at start, after an install)
                    string src = _source.Text.Trim().Trim('"');
                    if (src.Length > 0 && DriverService.SourceExists(src)) Preview(installed);
                    else if (_autoInstall) Fail(T("드라이버 소스를 찾을 수 없습니다"), src.Length > 0 ? src : T("지정한 소스가 없습니다."), T("설정에서 드라이버 소스를 고르세요."), 2);
                }
                else
                {   // a source already read opens fast: search it at once; an unread one can take minutes and waits for 드라이버 찾기
                    string src = _source.Text.Trim().Trim('"');
                    bool read = await Task.Run(() => { try { return DriverService.SourceExists(src) && DriverService.SourceListSaved(src); } catch (Exception) { return false; } });
                    if (read && !UseWaitCursor && !IsDisposed) Preview(installed);
                }
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                Fail(T("장치를 검색하지 못했습니다"), ex.Message,
                     _installOnly ? T("창을 닫고 관리자로 다시 실행해 보세요.") : T("'장치 다시 검색'을 누르세요."));
            }
        }

        void Preview() { Preview(null); }

        // installed: the install this search follows, told at the head of the status line.
        async void Preview(string installed)
        {
            string src = SourceOrComplain();
            if (src == null) return;
            SetBusy(true, T("매칭되는 드라이버 찾는 중..."));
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
                if (IsDisposed) return;   // closed meanwhile
                Log(string.Format(T("[드라이버 찾기] {0}  (기준: {1})"), src, present.Os));
                foreach (var e in errors) Log(T("  건너뜀(읽을 수 없음): ") + e);
                foreach (var c in choices.OrderBy(c => !c.Install).ThenBy(c => c.Inf.Path))
                    Log(string.Format("  {0} {1}\r\n      ← {2}: {3}", c.Install ? T("설치") : T("유지"), c.Inf, c.Device.Name.Trim(), c.Reason));
                int infs = choices.Where(c => c.Install).Select(c => c.Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                string summary = !anyInf ? T("이 소스에 .inf가 없습니다")
                               : choices.Count == 0 ? T("이 PC 하드웨어에 맞는 드라이버가 없습니다")
                               : string.Format(T("설치할 INF {0}개 (장치 {1}개), 지금 드라이버 유지 장치 {2}개, 소스에서 맞는 INF {3}개"),
                                               infs, choices.Count(c => c.Install), choices.Count(c => !c.Install), matching);
                Log("  → " + summary);
                _choices.Clear();
                _ticked.Clear();
                foreach (var c in choices)
                {
                    _choices[c.Device] = c;
                    if (c.Install && !_seen.Contains(TriedKey(c))) _ticked.Add(c.Device);
                }
                foreach (var d in _scan.Where(NoDriver))
                    Log(string.Format(T("  드라이버 없음: {0} (Windows에서는 정상, 소스에도 맞는 드라이버 없음) {1}"), d.Name.Trim(), d.HardwareIds[0]));
                _previewedSource = src;
                FillDevices();
                if (NothingLeft() && choices.Any(c => c.Install)) summary = T("더 설치할 드라이버가 없습니다. 장치를 체크하면 설치합니다.");
                else if (choices.Any(c => c.Install)) summary += T(". 체크한 장치만 설치합니다.");
                SetBusy(false, (installed != null ? T("설치 결과: ") + installed + " · " : "") + summary, installed != null && _installFailed);
                if (_installOnly && installed != null && !_all.Checked && _ticked.Count > 0)
                {   // a driver just installed brought up devices or drivers that weren't there before; _seen grows each time, so this ends
                    Log(string.Format(T("새로 찾은 장치 {0}개를 이어서 설치합니다."), _ticked.Count));
                    Install(_autoRun, true);
                }
                if (_autoInstall)
                {
                    _autoInstall = false;   // once, at start
                    if (_ticked.Count == 0)
                    {   // unattended: nothing to wait for
                        Log(T("자동 설치: 설치할 드라이버가 없어 끝냅니다."));
                        Finish(!anyInf || errors.Count > 0 ? 1 : 0);   // an empty or unreadable source is no success
                    }
                    else if (!_admin)
                    {
                        Log(T("자동 설치: 관리자 권한이 아니어서 설치하지 않았습니다."));
                        if (DriverService.AutoExit) Finish(2);
                    }
                    else if (ConfirmAutoInstall()) Install(true);
                    else if (DriverService.AutoExit) { Log(T("자동 설치를 취소했습니다.")); Finish(DriverService.Cancelled); }
                    else { Log(T("자동 설치를 취소했습니다.")); _status.Text = T("자동 설치를 취소했습니다. 체크를 확인하고 '설치'를 누르면 설치합니다."); }
                }
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                Fail(T("드라이버를 찾지 못했습니다"), ex.Message,
                     _installOnly ? T("설정에서 드라이버 소스를 확인하세요.") : T("드라이버 소스 경로를 확인하고 '드라이버 찾기'를 다시 누르세요."));
            }
        }

        void Install() { Install(false); }

        // auto = drvsetup's automatic install: failures open no box. followUp = the window goes on by itself with what the last install brought up.
        async void Install(bool auto, bool followUp = false)
        {
            _autoRun = auto;
            string src = SourceOrComplain();
            if (src == null) return;
            bool all = _all.Checked;
            List<string> infs = null;
            if (!all)
            {
                if (!string.Equals(_previewedSource, src, StringComparison.OrdinalIgnoreCase))
                {   // the ticks belong to a preview of this source: make one first
                    Log(T("먼저 드라이버를 찾아 설치할 장치를 확인합니다. 체크를 확인한 뒤 '설치'를 다시 누르세요."));
                    Preview();
                    return;
                }
                infs = _ticked.Select(d => _choices[d].Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (infs.Count == 0)
                {
                    Notice(T("체크한 장치가 없습니다. 설치할 장치를 체크하세요."));
                    return;
                }
            }
            var chosen = _ticked.Select(d => _choices[d]).ToList();
            if (!UseExtractFolder()) return;
            if (!followUp) { _doneSoFar = _rcSoFar = 0; _failedSoFar.Clear(); }
            if (!all) _seen.UnionWith(_choices.Values.Where(c => c.Install).Select(TriedKey));

            SetBusy(true, T("설치 중... (큰 드라이버 팩은 몇 분 걸릴 수 있습니다)"));
            Log(string.Format(T("[설치] {0}{1}"), src, all ? " (/all)" : string.Format(T(" (체크한 장치 {0}개, INF {1}개)"), _ticked.Count, infs.Count)));
            int rc;
            string output = "";
            lock (DriverService.KeptDirs) DriverService.KeptDirs.Clear();
            DriverService.InstalledInfs = 0;
            IProgress<InstallProgress> progress = new Progress<InstallProgress>(ShowProgress);   // made here: it calls back on this window's thread
            if (!all)
            {
                EndSteps();
                _unpacked.Clear();
                foreach (var c in chosen) _steps[c.Device] = new InstallProgress { Inf = c.Inf.Path };
                foreach (ListViewItem i in _devices.Items) ShowStep(i);
            }
            try
            {
                rc = await Task.Run(() =>
                {
                    string o;
                    int r = all ? DriverService.InstallFrom(src, true, out o) : DriverService.InstallSelected(src, chosen, out o, progress);
                    output = o;
                    return r;
                });
            }
            catch (Exception ex)
            {
                EndSteps();
                FillDevices();
                Fail(T("설치하지 못했습니다"), ex.Message,
                     T("드라이버 소스 파일과 풀어놓을 폴더의 빈 공간을 확인하고 '설치'를 다시 누르세요."));
                return;
            }
            Log(output.TrimEnd());
            rc = _rcSoFar = DriverService.Worse(_rcSoFar, rc);
            string result = Describe(rc) + Outcome(), kept;
            lock (DriverService.KeptDirs) kept = string.Join("\n", DriverService.KeptDirs);
            Log("  → " + result + (kept.Length > 0 ? T("\n  풀어놓은 드라이버(남겨 둠): ") + kept.Replace("\n", ", ") : ""));
            SetBusy(false, result.Replace("\n\n", " ").Replace('\n', ' '));
            if (DriverService.AutoExit)
            {
                if (_rebootAfter >= 0 && DriverService.InstalledInfs > 0) ScheduleReboot(result);
                Finish(rc);
                return;
            }
            if (_rebootAfter >= 0 && DriverService.InstalledInfs > 0)
            {
                if (ScheduleReboot(result)) return;
                result += T("\n\n재부팅을 예약하지 못했습니다. 드라이버를 마저 적용하려면 Windows를 직접 다시 시작하세요.");
            }
            _installResult = result.Replace("\n\n", " · ").Replace('\n', ' ');   // the rescan rewrites the status line
            _installFailed = rc != 0 && rc != 3010;
            Rescan(); // show which problem devices got fixed
        }

        static string TriedKey(DriverChoice c) { return c.Device.DeviceId + "|" + c.Inf.Path; }

        // How many devices the install went well for, and which ones it did not ("" for /all, which picks no devices).
        string Outcome()
        {
            var failed = _failedSoFar;
            failed.AddRange(_steps.Where(s => s.Value.Step == InstallStep.Failed).Select(s => NameOf(s.Key)));
            int done = _doneSoFar += _steps.Values.Count(s => s.Step == InstallStep.Done);
            if (done + failed.Count == 0) return "";
            return "\n\n" + string.Format(T("장치 {0}개 성공, {1}개 실패."), done, failed.Count)
                 + (failed.Count == 0 ? "" : "\n" + T("실패한 장치: ") + string.Join(", ", failed.Take(10)) + (failed.Count > 10 ? ", ..." : ""));
        }

        // The 판단 column: a driver still recommended right after this window installed it says so, and is not ticked again.
        string Verdict(DriverChoice c)
        {
            int rc;
            if (!c.Install) return T("지금 드라이버 유지 권장");
            if (!_tried.TryGetValue(TriedKey(c), out rc)) return T("설치 권장");
            return rc == 0 ? T("적용 안 됨") : rc == 3010 ? T("재부팅 후 적용") : string.Format(T("설치 실패 (코드 {0})"), rc);
        }

        // Written as it happens: when an install freezes the PC, the log's last line names the driver.
        void LogStep(InstallProgress p, List<DeviceInfo> devices)
        {
            string pack = p.Inf.Substring(0, p.Inf.IndexOf(DriverService.PackSep) + 1);
            if (p.Step == InstallStep.Extracting && !_unpacked.Any(i => i.StartsWith(pack, StringComparison.OrdinalIgnoreCase)))
                Log(T("  푸는 중: ") + (pack.Length > 0 ? pack.TrimEnd(DriverService.PackSep) : LastName(_source.Text.Trim().Trim('"'))));
            else if (p.Step == InstallStep.Installing) Log(string.Format(T("  설치 시작: {0} ← {1}"), p.Inf, string.Join(", ", devices.Select(NameOf).Distinct())));
            else if (p.Step >= InstallStep.Done) Log(string.Format(T("  설치 끝: {0} (종료 코드 {1})"), p.Inf, p.Code));
        }

        // One step of the install: the row being installed stands out, a done one leaves "설치할 장치", a failed one stays in red.
        void ShowProgress(InstallProgress p)
        {
            var devices = _steps.Where(s => string.Equals(s.Value.Inf, p.Inf, StringComparison.OrdinalIgnoreCase)).Select(s => s.Key).ToList();
            if (devices.Count == 0) return;
            LogStep(p, devices);
            foreach (var d in devices)
            {
                _steps[d] = p;
                if (p.Step >= InstallStep.Done) _tried[TriedKey(_choices[d])] = p.Code;
                if (p.Step == InstallStep.Done) _ticked.Remove(d);
            }
            _filling = true;
            _devices.BeginUpdate();
            // Once a scrolled list's rows fit the page, removing one scrolls it back too far (top index -1): the rows
            // left then stand a row or two low, or aren't drawn at all. So to the top first (a class row can go with each).
            if (p.Step == InstallStep.Done && _devices.Items.Count > 0
                && _devices.Items.Count - 2 * devices.Count <= (int)Dark.SendMessage(_devices.Handle, 0x1028 /* LVM_GETCOUNTPERPAGE */, IntPtr.Zero, IntPtr.Zero))
                _devices.EnsureVisible(0);
            foreach (var item in _devices.Items.Cast<ListViewItem>().Where(i => devices.Contains(i.Tag as DeviceInfo)).ToList())
            {
                if (_navKey == NeedKey && p.Step == InstallStep.Done) { item.Remove(); continue; }
                ShowStep(item);
                if (p.Step == InstallStep.Installing) item.EnsureVisible();
            }
            foreach (var head in _devices.Items.Cast<ListViewItem>().Where(i => i.Tag is string).ToList())
            {
                int left = ClassRows(head).Count();
                if (left == 0) head.Remove(); else head.Text = string.Format("{0} ({1})", head.Tag, left);
            }
            _devices.EndUpdate();
            _filling = false;
            SyncClassTicks();
            if (_installOnly && p.Step == InstallStep.Done) { RefreshSetupView(); UpdateInstallButton(); }
            _count.Text = string.Format(T("{0}개"), _devices.Items.Cast<ListViewItem>().Count(i => i.Tag is DeviceInfo));
            // Packs are extracted while others install: the status line goes by the install, and by the extracting only when that is all there is.
            if (p.Step == InstallStep.Extracting) _unpacked.Add(p.Inf);
            int at = Math.Min(_steps.Count, 1 + _steps.Values.Count(s => s.Step >= InstallStep.Done));
            if (_steps.Values.Any(s => s.Step == InstallStep.Extracting) && !_steps.Values.Any(s => s.Step == InstallStep.Installing))
                _status.Text = string.Format(T("드라이버를 푸는 중 ({0}/{1})... 큰 드라이버 팩은 몇 분 걸릴 수 있습니다."), _steps.Values.Count(s => _unpacked.Contains(s.Inf)), _steps.Count);
            else if (p.Step == InstallStep.Installing) _status.Text = string.Format(T("설치 중 ({0}/{1}): {2}"), at, _steps.Count, string.Join(", ", devices.Select(NameOf).Distinct()));
        }

        // A device's row while its driver is installed.
        void ShowStep(ListViewItem item)
        {
            InstallProgress p;
            var d = item.Tag as DeviceInfo;
            if (d == null || !_steps.TryGetValue(d, out p)) return;
            bool now = p.Step == InstallStep.Installing;
            item.SubItems[3].Text = now ? T("설치 중...") : p.Step == InstallStep.Waiting ? T("대기 중") : p.Step == InstallStep.Extracting ? T("푸는 중...") : p.Step == InstallStep.Extracted ? T("압축 해제됨")
                                  : p.Step == InstallStep.Done ? T("설치 완료") : string.Format(T("설치 실패 (코드 {0})"), p.Code);
            item.ForeColor = p.Step == InstallStep.Waiting || p.Step == InstallStep.Extracted ? Dark.Muted : p.Step == InstallStep.Done ? Dark.Good : p.Step == InstallStep.Failed ? Dark.Bad : Dark.Info;
            item.BackColor = now ? Dark.RowSel : Color.Empty;
        }

        // An install that stopped, or the next one: only what got installed keeps its mark.
        void EndSteps()
        {
            foreach (var d in _steps.Where(s => s.Value.Step != InstallStep.Done).Select(s => s.Key).ToList()) _steps.Remove(d);
        }

        // Windows' restart countdown after an install; the box can cancel it (no box, and the window
        // closes, with RebootSilent). False = it didn't start.
        bool ScheduleReboot(string result)
        {
            string o;
            int rc = DriverService.Reboot(_rebootAfter, out o);
            if (rc != 0) { Log(T("재부팅을 예약하지 못했습니다: ") + o.Trim()); return false; }   // the caller's result says so
            Log(string.Format(T("  → {0}초 뒤 재부팅합니다."), _rebootAfter));
            DriverService.RebootNeeded = false;   // the box below asks; 마침 need not again
            if (DriverService.AutoExit) return true;   // the caller closes the window
            if (DriverService.RebootSilent) { Close(); return true; }   // ini RebootSilent=1: no box, Windows' countdown goes on
            if (Dark.Message(this, string.Format(T("설치 결과: {0}\n\n{1}초 뒤 재부팅합니다. 재부팅하지 않으려면 '재부팅 취소'를 누르세요."), result, _rebootAfter),
                             T("드라이버 설치"), MessageBoxButtons.OKCancel, MessageBoxIcon.Information, yes: T("재부팅"), no: T("재부팅 취소")) == DialogResult.Cancel)
            {
                if (DriverService.CancelReboot() == 0) Log(T("  → 재부팅을 취소했습니다."));
                else
                {
                    Log(T("  → 재부팅 취소 실패 (이미 시작됨?)"));
                    Dark.Message(this, T("재부팅을 취소하지 못했습니다. 이미 시작됐을 수 있으니 열려 있는 작업을 바로 저장하세요."),
                                 T("드라이버 설치"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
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
                Fail(T("드라이버를 풀어놓을 폴더를 만들 수 없습니다"), dir + ": " + ex.Message,
                     _installOnly ? T("설정에서 쓸 수 있는 다른 폴더를 고르세요.") : T("'풀 폴더' 단추로 쓸 수 있는 다른 폴더를 고르세요."));
                return false;
            }
            if (dir == DriverService.ExtractFolder && _deleteExtracted.Checked == DriverService.DeleteExtracted) return true;
            DriverService.ExtractFolder = dir;
            DriverService.DeleteExtracted = _deleteExtracted.Checked;
            try { DriverService.SaveSettings(DriverService.SettingsFile); }
            catch (Exception ex) { Log(T("설정을 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message); }
            Log(T("드라이버를 풀어놓을 폴더: ") + (dir.Length > 0 ? dir : DriverService.DefaultExtractFolder + T(" (기본)")) + (_deleteExtracted.Checked ? T(" (설치 후 삭제)") : T(" (설치 후 남겨 둠)")));
            return true;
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
                Log(T("관리자 권한 요청이 취소되었습니다."));
            }
        }

        void ShowSource()
        {
            string src = _source.Text.Trim();
            _sourceShow.Text = src.Length > 0 ? src : T("설정에서 드라이버 폴더나 팩 파일을 고르세요");
            _sourceShow.ForeColor = src.Length > 0 ? Dark.Text : Dark.Muted;
            string name = src.Length == 0 ? T("없음") : LastName(src.Trim('"'));
            _sourceBtn.Text = name.Length > 0 ? name : src;
            _tips.SetToolTip(_sourceBtn, src.Length > 0 ? src : T("드라이버 폴더나 팩 파일을 고르세요 (창에 끌어다 놓아도 됩니다)"));
        }

        // "D:\drv\SDIO\" -> "SDIO" (Path.GetFileName throws on some characters a typed path can hold).
        static string LastName(string path)
        {
            path = path.TrimEnd('\\');
            return path.Substring(path.LastIndexOf('\\') + 1);
        }

        // drvsetup.exe: the source, the extract folder and the automatic install and restart, saved to the ini.
        void EditSetupSettings()
        {
            float k = DeviceDpi / 96f;
            using (var dlg = new Form
            {
                Text = T("PackLoom - 설정"), Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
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
                var deleteExtracted = new CheckBox { Text = T("설치 후 풀어놓은 드라이버 삭제"), AutoSize = true, Checked = _deleteExtracted.Checked };
                var autoInstall = new CheckBox { Text = T("자동 설치: 시작하면 체크된 장치를 묻지 않고 설치"), AutoSize = true, Checked = DriverService.AutoInstall };
                var delay = seconds(DriverService.AutoInstallDelay.ToString());
                var reboot = new CheckBox { Text = T("자동 재부팅: 드라이버를 설치하면"), AutoSize = true, Checked = DriverService.RebootAfter >= 0 };
                var rebootSec = seconds((DriverService.RebootAfter >= 0 ? DriverService.RebootAfter : 60).ToString());
                var notice = new CheckBox { Text = T("재부팅 알림 창 표시 (재부팅을 취소할 수 있음)"), AutoSize = true, Checked = !DriverService.RebootSilent };
                // "auto", then each language by its own name; codes[i] goes to the ini.
                var codes = new[] { "auto" }.Concat(Lang.Available()).ToList();
                // Margin: the theme (Dark.Combo) makes it 8 px taller after its row is measured, which would clip it (a combo box ignores MinimumSize's height).
                var language = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = (int)(200 * k), Margin = new Padding(3, 3, 3, (int)(11 * k)), AccessibleName = T("언어") };
                language.Items.AddRange(codes.Select(c => (object)(c == "auto" ? T("자동 (Windows 언어)") : Lang.NameOf(c))).ToArray());
                language.SelectedIndex = Math.Max(0, codes.FindIndex(c => c.Equals(DriverService.Language, StringComparison.OrdinalIgnoreCase)));
                Button folder = new Button(), file = new Button(), extractBtn = new Button(), ok = new Button(), cancel = new Button();
                Setup(folder, T("폴더..."), () =>
                {
                    var picked = Dark.PickFolder(dlg, T("드라이버(.inf)가 들어 있는 폴더를 고르세요"), DriverService.BrowseStart(source.Text));
                    if (picked != null) source.Text = picked;
                });
                Setup(file, T("파일..."), () =>
                {
                    using (var pick = new OpenFileDialog
                    {
                        Title = T("드라이버 팩 파일"), Filter = T("드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim|모든 파일 (*.*)|*.*"),
                        InitialDirectory = DriverService.BrowseStart(source.Text)
                    })
                        if (pick.ShowDialog(dlg) == DialogResult.OK) source.Text = pick.FileName;
                });
                Setup(extractBtn, T("폴더..."), () =>
                {
                    var picked = Dark.PickFolder(dlg, T("설치할 드라이버를 풀어놓을 폴더"), DriverService.BrowseStart(extract.Text));
                    if (picked != null) extract.Text = picked;
                });
                Setup(ok, T("확인"), () => { });
                Setup(cancel, T("취소"), () => { });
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
                Func<Label> error = () => Dark.ErrorLabel((int)(480 * k));
                Label badSource = error(), badExtract = error(), badDelay = error(), badReboot = error();
                Action<Control, int> wide = (c, indent) =>
                {
                    c.Margin = new Padding((int)(indent * k), c.Margin.Top, c.Margin.Right, c.Margin.Bottom);
                    grid.Controls.Add(c, 0, grid.RowCount);
                    grid.SetColumnSpan(c, 4);
                    grid.RowCount++;
                };
                grid.Controls.Add(label(T("소스")), 0, 0);
                grid.Controls.Add(source, 1, 0);
                grid.Controls.Add(folder, 2, 0);
                grid.Controls.Add(file, 3, 0);
                grid.Controls.Add(badSource, 1, 1);
                grid.SetColumnSpan(badSource, 3);
                grid.Controls.Add(label(T("풀 폴더")), 0, 2);
                grid.Controls.Add(extract, 1, 2);
                grid.Controls.Add(extractBtn, 2, 2);
                grid.Controls.Add(badExtract, 1, 3);
                grid.SetColumnSpan(badExtract, 3);
                grid.RowCount = 4;
                wide(note(string.Format(T("소스를 비우면 drvsetup.exe 옆의 drivers 폴더, 풀 폴더를 비우면 {0}"), DriverService.DefaultExtractFolder)), 0);
                wide(deleteExtracted, 0);
                wide(autoInstall, 0);
                wide(line(new Control[] { label(T("설치 전")), delay, label(T("초 동안 취소할 수 있게 기다림 (0 = 바로 설치)")) }), 20);
                wide(badDelay, 20);
                wide(line(new Control[] { reboot, rebootSec, label(T("초 뒤 재부팅")) }), 0);
                wide(badReboot, 20);
                wide(notice, 20);
                wide(line(new Control[] { label(T("언어")), language }), 0);
                wide(note(T("자동 설치와 언어는 다음에 drvsetup을 실행할 때부터 적용됩니다.")), 0);
                var about = new Button { AutoSize = true };
                Setup(about, T("정보 및 라이선스..."), () => Dark.About(dlg));
                wide(about, 0);
                var buttons = Dark.ButtonBar(k, ok, cancel);
                dlg.Controls.Add(grid);
                dlg.Controls.Add(buttons);
                Dark.Apply(dlg);
                dlg.ClientSize = new Size(dlg.ClientSize.Width, grid.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height + buttons.GetPreferredSize(new Size(dlg.ClientSize.Width, 0)).Height);

                string src = null, dir = null;
                int wait = 0, rebootAfter = -1;
                Dark.Require(dlg, () =>
                {
                    src = source.Text.Trim().Trim('"');
                    dir = extract.Text.Trim().Trim('"');
                    if (src.Length > 0 && !DriverService.SourceExists(src)) return Tuple.Create(badSource, (Control)source, T("소스가 없습니다: ") + src);
                    if (!int.TryParse(delay.Text.Trim(), out wait) || wait < 0)
                    {
                        if (autoInstall.Checked) return Tuple.Create(badDelay, (Control)delay, T("설치 전 기다릴 시간은 0 이상의 초로 적으세요."));
                        wait = DriverService.AutoInstallDelay;   // not used now, and its field is disabled: as it was
                    }
                    if (reboot.Checked && (!int.TryParse(rebootSec.Text.Trim(), out rebootAfter) || rebootAfter < 0))
                        return Tuple.Create(badReboot, (Control)rebootSec, T("재부팅까지의 시간은 0 이상의 초로 적으세요."));
                    try { if (dir.Length > 0) Directory.CreateDirectory(dir); }
                    catch (Exception ex) { return Tuple.Create(badExtract, (Control)extract, T("드라이버를 풀어놓을 폴더를 만들 수 없습니다") + ": " + ex.Message); }
                    return null;
                });
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    if (src.Length == 0) src = DriverService.DefaultSource();
                    bool newSource = !string.Equals(src, _source.Text.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
                    _source.Text = src;
                    DriverService.LastSource = IsDefaultSource(src) ? "" : src;
                    _extract.Text = DriverService.ExtractFolder = dir;
                    DriverService.DeleteExtracted = deleteExtracted.Checked;
                    _deleteExtracted.Checked = deleteExtracted.Checked;
                    DriverService.AutoInstall = autoInstall.Checked;
                    DriverService.AutoInstallDelay = wait;
                    DriverService.RebootAfter = reboot.Checked ? rebootAfter : -1;
                    DriverService.RebootSilent = !notice.Checked;
                    if (language.SelectedIndex > 0 || DriverService.Language != "auto") DriverService.Language = codes[language.SelectedIndex];
                    _rebootAfter = DriverService.RebootAfter;   // for this run's install too
                    string msg;
                    bool saved = false;
                    try { DriverService.SaveSettings(DriverService.SettingsFile); saved = true; msg = T("설정을 저장했습니다 → ") + DriverService.SettingsFile; }
                    catch (Exception ex) { msg = T("설정을 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message; }
                    Log(msg);
                    _status.Text = msg;
                    _dot.Failed = !saved;
                    if (newSource && src.Length > 0) Preview();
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
                Text = T("PackLoom - 자동 설치"), Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size((int)(440 * k), 100), ShowInTaskbar = false
            })
            using (var timer = new System.Windows.Forms.Timer { Interval = 1000 })
            {
                var text = new Label { AutoSize = true, MaximumSize = new Size((int)(410 * k), 0), Margin = new Padding((int)(14 * k)) };
                Func<string> say = () => string.Format(T("체크한 장치 {0}개에 {1}초 뒤 드라이버를 설치합니다.\n설치하지 않으려면 '취소'를 누르세요."), _ticked.Count, left);
                text.Text = say();
                Button now = new Button(), cancel = new Button();
                Setup(now, T("지금 설치"), () => { });
                Setup(cancel, T("취소"), () => { });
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
            var picked = Dark.PickFolder(this, T("드라이버(.inf)가 들어 있는 폴더를 고르세요"), DriverService.BrowseStart(_source.Text));
            if (picked != null) { _source.Text = picked; DriverService.RememberSource(picked); Preview(); }
        }

        void BrowseFile()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = T("드라이버 팩 파일"),
                Filter = T("드라이버 팩 (*.zip;*.7z;*.wim)|*.zip;*.7z;*.wim|모든 파일 (*.*)|*.*"),
                InitialDirectory = DriverService.BrowseStart(_source.Text)
            })
                if (dlg.ShowDialog(this) == DialogResult.OK) { _source.Text = dlg.FileName; DriverService.RememberSource(dlg.FileName); Preview(); }
        }

        // Ctrl+C on the device list copies name + all hardware IDs (handy for checking INFs).
        void CopySelectedDevices(object sender, KeyEventArgs e)
        {
            if (!(e.Control && e.KeyCode == Keys.C) || _devices.SelectedItems.Count == 0) return;
            var lines = _devices.SelectedItems.Cast<ListViewItem>()
                .Select(i => i.Tag as DeviceInfo).Where(d => d != null)
                .Select(d => d.Name + "\r\n  " + string.Join("\r\n  ", d.HardwareIds.Concat(d.CompatibleIds)));
            Clipboard.SetText(string.Join("\r\n", lines));
        }

        // ---- helpers ----

        // Left list "설치할 장치" (default): devices that need a driver (a recommended install after
        // preview, a problem device, a ticked one). Others: problems, every device, one class.
        bool Needed(DeviceInfo d)
        {
            DriverChoice c;
            InstallProgress p;
            if (_steps.TryGetValue(d, out p) && p.Step == InstallStep.Done) return false;
            return d.HasProblem || _ticked.Contains(d) || (_choices.TryGetValue(d, out c) && c.Install);
        }

        // Told apart from "설치할 장치": nothing is wrong with it and there is nothing to install for it.
        bool NoDriver(DeviceInfo d) { return DriverService.HasNoDriver(d) && !_choices.ContainsKey(d); }

        static string ClassOf(DeviceInfo d) { bool guessed; return DriverService.DeviceClass(d, out guessed); }

        void RefreshNav()
        {
            var items = new List<NavItem>
            {
                new NavItem { Key = NeedKey, Text = T("설치할 장치"), Count = _scan.Count(Needed).ToString() },
                new NavItem { Key = ProblemKey, Text = T("문제 장치"), Count = _scan.Count(d => d.HasProblem).ToString(), Warn = _scan.Any(d => d.HasProblem) },
                new NavItem { Key = NoDriverKey, Text = T("드라이버 없음"), Count = _scan.Count(NoDriver).ToString() },
                new NavItem { Key = AllKey, Text = T("모든 장치"), Count = _scan.Count.ToString() },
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

        // What the list calls a device, and what Windows calls it now when that differs.
        string NameOf(DeviceInfo d)
        {
            DriverChoice c;
            return _choices.TryGetValue(d, out c) ? c.Name : d.Name.Trim();
        }

        string NameNow(DeviceInfo d) { return NameOf(d) == d.Name.Trim() ? "" : T("지금 이름: ") + d.Name.Trim(); }

        // In "설치할 장치" a ticked device always stays listed, so nothing gets installed out of sight;
        // the search looks at names and hardware IDs.
        void FillDevices()
        {
            RefreshNav();
            var nav = (NavItem)_nav.SelectedItem;
            string q = _search.Text.Trim();
            Func<DeviceInfo, bool> shown = _navKey == NeedKey ? Needed : _navKey == ProblemKey ? (Func<DeviceInfo, bool>)(d => d.HasProblem)
                                         : _navKey == NoDriverKey ? NoDriver
                                         : _navKey == AllKey ? (Func<DeviceInfo, bool>)(d => true) : d => string.Equals(ClassOf(d), _navKey, StringComparison.CurrentCultureIgnoreCase);
            if (_installOnly) shown = SetupFilter();
            _filling = true;
            _devices.BeginUpdate();
            _devices.Items.Clear();
            if (_classFont == null) _classFont = new Font(_devices.Font, FontStyle.Bold);
            // Device Manager style: a row per device class, its devices under it; one class picked on the left needs no class row.
            bool grouped = (!_installOnly || _advanced) && (_navKey == NeedKey || _navKey == ProblemKey || _navKey == NoDriverKey || _navKey == AllKey);
            int indent = grouped ? (int)(20 * DeviceDpi / 96f) : 0;   // IndentCount, in the 1 px row-height images: the check box steps in under its class row
            int count = 0;
            DriverChoice c;
            foreach (var g in _scan.Where(d => shown(d) && (q.Length == 0 || d.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                                                            || NameOf(d).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                                                            || d.HardwareIds.Any(h => h.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)))
                                   .GroupBy(d => grouped ? ClassOf(d) : "")
                                   .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                if (grouped)
                    _devices.Items.Add(new ListViewItem(new[] { string.Format("{0} ({1})", g.Key, g.Count()), "", "", "", "" }) { Tag = g.Key, Font = _classFont });
                foreach (var d in g.OrderByDescending(d => _ticked.Contains(d))
                                        .ThenByDescending(d => d.HasProblem)
                                        .ThenBy(d => NameOf(d)))
                {
                    bool has = _choices.TryGetValue(d, out c);
                    count++;
                    string infLine = has ? c.Inf.Path.Substring(c.Inf.Path.LastIndexOfAny(new[] { '/', '\\', '|' }) + 1) + " · "   // "pack.7z|dir/x.inf" -> x.inf
                                         + (d.DriverInf != null && d.DriverVersion != null ? d.DriverVersion + " → " : "") + c.Inf.Version : null;
                    var item = new ListViewItem(new[]
                    {
                        NameOf(d) + (has && !_installOnly ? "\n" + infLine : ""),
                        Status(d),
                        has ? string.Format("{0} ({1:yyyy-MM-dd}, {2})", c.Inf.Path, c.Inf.Date, c.Inf.Version)
                            : (d.HasProblem || NoDriver(d)) && _previewedSource != null ? T("소스에 맞는 드라이버 없음") : "",
                        has ? Verdict(c) : _installOnly && _previewedSource != null ? T("소스에 맞는 드라이버 없음") : "",
                        d.HardwareIds.Length > 0 ? d.HardwareIds[0] : d.DeviceId
                    }) { Tag = d, Checked = _ticked.Contains(d), IndentCount = indent };
                    if (_installOnly)
                    {
                        item.SubItems[1].Text = d.DriverVersion == null ? "—" : d.DriverVersion.ToString();
                        item.SubItems[2].Text = has ? (_advanced ? infLine : Convert.ToString(c.Inf.Version)) : "—";
                        item.SubItems[3].Text = SetupDecision(d, has ? c : null);
                    }
                    if (has) item.ToolTipText = _installOnly ? infLine + "\r\n" + ShortReason(d, c) : c.Reason;
                    if (has && c.Install && _tried.ContainsKey(TriedKey(c))) item.ToolTipText += "\r\n" + Verdict(c);
                    if (NameNow(d) != "") item.ToolTipText += "\r\n" + NameNow(d);
                    // drvsetup.exe: whatever needs a driver is blue, also when Windows runs it on none. Red there = an install that failed.
                    if (d.HasProblem && d.ErrorCode != 22 && !_installOnly) item.ForeColor = Dark.Bad;
                    else if (has && c.Install || _installOnly && d.HasProblem && _previewedSource == null) item.ForeColor = Dark.Info;
                    else if (d.ErrorCode == 22) item.ForeColor = Dark.Muted;
                    else if (!has) item.ForeColor = Dark.Muted;
                    ShowStep(item);
                    _devices.Items.Add(item);
                }
            }
            SyncClassTicks();
            _devices.ShowItemToolTips = true;
            _devices.EndUpdate();
            if (IsHandleCreated) BeginInvoke((Action)(() => { if (_installOnly) FitSetupColumns(); else Wb.Fit(_devices); }));   // once the scroll bar the rows bring is there
            _filling = false;
            _title.Text = nav.Text;
            _count.Text = string.Format(T("{0}개"), count);
            if (_installOnly) RefreshSetupView();
            Dark.RefreshHeader(_devices);
            ShowInspector(null);
            if (_installOnly) UpdateInstallButton(); else UpdateInstallStatus();
        }

        // drvsetup's tooltip: why this driver, in a few words (Reason is the long English line of the log).
        static string ShortReason(DeviceInfo d, DriverChoice c)
        {
            string r = c.Reason ?? "";
            if (r.StartsWith("disk drive")) return T("디스크는 Windows 드라이버를 유지 (자동으로 고르지 않음)");
            if (r.StartsWith("storage controller")) return T("저장장치 컨트롤러가 정상이라 유지 (자동으로 고르지 않음)");
            if (r.StartsWith("no driver installed") || d.ErrorCode == 28) return T("드라이버가 없어 설치");
            if (r.StartsWith("device has a problem")) return string.Format(T("장치에 문제가 있어 설치 (코드 {0})"), d.ErrorCode);
            if (r.StartsWith("basic display driver")) return T("기본 디스플레이 드라이버만 있어 설치");
            if (r.StartsWith("current driver's rank unknown")) return T("지금 드라이버를 알 수 없어 유지");
            if (r.StartsWith("current driver ranks same or better")) return T("지금 드라이버가 같거나 더 맞아 유지");
            if (r.StartsWith("better rank, but catalog not signed")) return T("더 맞지만 이 Windows용 서명이 없어 유지");
            if (r.StartsWith("better rank than current driver")) return T("지금 드라이버보다 더 맞아 설치");
            int cut = r.IndexOf(" [");
            return cut > 0 ? r.Substring(0, cut) : r;
        }

        // The device rows under a class row, up to the next class row.
        IEnumerable<ListViewItem> ClassRows(ListViewItem head)
        {
            for (int i = head.Index + 1; i < _devices.Items.Count && _devices.Items[i].Tag is DeviceInfo; i++) yield return _devices.Items[i];
        }

        static string DisksByHand { get { return T("디스크와 저장장치 컨트롤러는 한꺼번에 체크되지 않습니다. 필요하면 장치를 하나씩 체크하세요."); } }

        bool HasChoice(ListViewItem row) { return _choices.ContainsKey((DeviceInfo)row.Tag); }

        // Ticking a class or the whole list leaves disks out (see DriverService.OnlyByHand), so "all" is every other row; with disks only, every one.
        static bool AllTicked(List<ListViewItem> rows)
        {
            var most = rows.Where(i => !DriverService.OnlyByHand((DeviceInfo)i.Tag)).ToList();
            if (most.Count == 0) most = rows;
            return most.Count > 0 && most.All(i => i.Checked);
        }

        // A class row is ticked when every device in it that has a driver to install is.
        void SyncClassTicks()
        {
            bool was = _filling;
            _filling = true;
            foreach (ListViewItem head in _devices.Items)
            {
                if (head.Tag is DeviceInfo) continue;
                bool all = AllTicked(ClassRows(head).Where(HasChoice).ToList());
                if (head.Checked != all) head.Checked = all;
            }
            _filling = was;
        }

        // The selected device: its driver now, the one chosen from the source and why, its IDs.
        void ShowInspector(DeviceInfo d)
        {
            if (d == null)
            {
                _inName.Text = T("장치를 고르세요");
                _inSub.Text = _inNow.Text = _inDriver.Text = _inWhy.Text = _inIds.Text = "";
                return;
            }
            DriverChoice c;
            bool has = _choices.TryGetValue(d, out c);
            _inName.Text = NameOf(d);
            _inSub.Text = Status(d) + " · " + ClassOf(d) + (NameNow(d) == "" ? "" : "\n" + NameNow(d));
            _inNow.Text = d.DriverInf == null ? T("없음")
                        : d.DriverInf + (d.DriverDate == DateTime.MinValue ? "" : string.Format("\n{0:yyyy-MM-dd} · {1}", d.DriverDate, d.DriverVersion));
            _inDriver.Text = has ? string.Format("{0}\n{1:yyyy-MM-dd} · {2}", c.Inf.Path, c.Inf.Date, c.Inf.Version)
                           : _previewedSource == null ? T("'드라이버 찾기'를 누르면 소스에서 고릅니다") : T("소스에 맞는 드라이버 없음");
            _inWhy.Text = has ? Verdict(c) + ": " + c.Reason : "";
            _inWhy.ForeColor = has && c.Install ? Dark.Info : Dark.Text;
            var ids = d.HardwareIds.Concat(d.CompatibleIds).ToList();
            _inIds.Text = string.Join("\n", ids.Take(8)) + (ids.Count > 8 ? string.Format(T("\n... 외 {0}개 (Ctrl+C로 모두 복사)"), ids.Count - 8) : "");
        }

        // drvsetup.exe: the drivers were looked up, nothing is ticked and nothing recommended is left untried. 설치 is then 마침, which closes.
        bool NothingLeft()
        {
            return _installOnly && _previewedSource != null && !_all.Checked && _ticked.Count == 0
                   && !_choices.Values.Any(c => c.Install && !_seen.Contains(TriedKey(c)));
        }

        // 마침: when an installed driver needs a restart, the user picks: restart now, or just close.
        void CloseOrReboot()
        {
            if (DriverService.RebootNeeded
                && Dark.Message(this, T("설치한 드라이버를 적용하려면 재부팅해야 합니다. 지금 재부팅할까요?\n\n재부팅하려면 열려 있는 작업을 먼저 저장하세요."),
                                T("드라이버 설치"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, yes: T("지금 재부팅"), no: T("그냥 종료")) == DialogResult.Yes)
            {
                string o;
                if (DriverService.Reboot(0, out o) != 0)
                {
                    Log(o.Trim());
                    Notice(T("재부팅하지 못했습니다. 드라이버를 마저 적용하려면 Windows를 직접 다시 시작하세요."));
                    return;
                }
            }
            Close();
        }

        void UpdateInstallButton()
        {
            if (_installOnly) RefreshSimple();
            _install.Text = NothingLeft() ? T("마침") : _previewedSource != null && _ticked.Count > 0 ? string.Format(T("설치 ({0})"), _ticked.Count) : T("설치");
        }

        void UpdateInstallStatus()
        {
            UpdateInstallButton();
            if (_installOnly && (UseWaitCursor || _all.Checked)) return;
            if (_previewedSource == null) return;
            int infs = _ticked.Select(d => _choices[d].Inf.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            _dot.Failed = false;
            _status.Text = string.Format(T("체크한 장치 {0}개 (INF {1}개)를 설치합니다.{2}"), _ticked.Count, infs,
                                         _installOnly || _navKey == AllKey ? "" : T(" 다른 장치는 왼쪽 '모든 장치'에서 고를 수 있습니다."));
        }

        // Matching uses the scan already on screen; scan again only if there is none yet.
        HwidSet PresentIds()
        {
            return _scan.Count > 0 ? HwidSet.FromDevices(_scan) : DriverService.PresentHardwareIds();
        }

        static bool IsDefaultSource(string src) { return string.Equals(src.TrimEnd('\\'), DriverService.DefaultSource(), StringComparison.OrdinalIgnoreCase); }

        string SourceOrComplain()
        {
            string src = _source.Text.Trim().Trim('"');
            if (src.Length == 0 || !DriverService.SourceExists(src))
            {
                if (Unattended) Fail(T("드라이버 소스를 찾을 수 없습니다"), src, T("설정에서 드라이버 소스를 고르세요."), 2);   // it went away meanwhile
                else Notice(T("드라이버 폴더나 드라이버 팩 파일(.zip/.7z/.wim)을 먼저 고르세요. 창에 끌어다 놓아도 됩니다."));
                return null;
            }
            if (!(_installOnly && DriverService.LastSource.Length == 0 && IsDefaultSource(src))) DriverService.RememberSource(src);
            return src;
        }

        void SetBusy(bool busy, string status, bool failed = false)
        {
            foreach (var c in new Control[] { _sourceBtn, _extractBtn, _all, _preview, _rescan, _elevate, _settingsBtn })
                c.Enabled = !busy;
            _install.Enabled = !busy && (_admin || NothingLeft());
            _progress.Visible = busy;
            UseWaitCursor = busy;
            if (_installOnly)
            {
                _setupToolbar.Enabled = _modeButton.Enabled = _advancedBtn.Enabled = !busy;
                RefreshSimple();
            }
            _status.Text = status;
            _dot.Failed = failed;
        }

        // Something to do first: in the status line with a red dot, not in a box.
        void Notice(string text)
        {
            Log(text);
            _status.Text = text;
            _dot.Failed = true;
        }

        // log: null = there already.
        internal void ShowError(string status, string log)
        {
            if (log != null) Log(log);
            _status.Text = status;
            _dot.Failed = true;
        }

        // A failure: why in the log, what failed and what to do in the status line; drvsetup.exe has no log, so there why too.
        // /auto ends here, with that exit code.
        void Fail(string what, string why, string next, int exitCode = 1)
        {
            Log(what + ": " + why);
            SetBusy(false, what + ". " + next + (_installOnly ? " (" + why.Replace("\r\n", " ").Replace('\n', ' ') + ")" : ""), true);
            _autoInstall = false;   // given up: a source picked later by hand must not start it
            if (DriverService.AutoExit) Finish(exitCode);
        }

        internal void Log(string text)
        {
            text = string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, text.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            _log.AppendText(text);
            if (_logFile == null) return;
            try
            {   // past Windows' cache: a PC that freezes and is switched off keeps the lines
                var bytes = Encoding.UTF8.GetBytes(text);
                using (var f = new FileStream(_logFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough)) f.Write(bytes, 0, bytes.Length);
            }
            catch (Exception) { }
        }

        // /auto: logs\drvsetup_<PC>_<time>.log beside the exe, or in %TEMP% when that can't be written (a read-only share).
        internal void StartLogFile()
        {
            string name = string.Format("drvsetup_{0}_{1:yyyyMMdd_HHmmss}.log", Environment.MachineName, DateTime.Now);
            foreach (var dir in new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs"), Path.GetTempPath() })
                try
                {
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, name), "", Encoding.UTF8);
                    _logFile = Path.Combine(dir, name);
                    break;
                }
                catch (Exception) { }
            Log(string.Format(T("[시작] {0:yyyy-MM-dd} {1}, 소스: {2}"), DateTime.Now, Environment.MachineName, _source.Text));
        }

        void Finish(int exitCode)
        {
            if (DriverService.AutoExit)
            {
                Log(T("[종료] 종료 코드 ") + exitCode);
                Environment.ExitCode = exitCode;
            }
            Close();
        }

        static string Status(DeviceInfo d)
        {
            if (!d.HasProblem) return DriverService.HasNoDriver(d) ? T("드라이버 없음") : d.DriverInf != null && HwidSet.IsInBox(d.DriverInf) ? T("기본 드라이버") : T("정상");
            if (d.ErrorCode == 28) return T("설치 안 됨");
            if (d.ErrorCode == 22) return T("사용 안 함");
            return string.Format(T("문제 (코드 {0})"), d.ErrorCode);
        }

        static string Describe(int rc)
        {
            if (rc == 0) return T("완료");
            if (rc == 3010) return T("완료 (재부팅 필요)");
            return string.Format(T("실패 또는 일부 실패 (pnputil 종료 코드 {0})"), rc);
        }
    }
}
