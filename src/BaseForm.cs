using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DrvInstaller
{
    // 도구 ▾ → SDIO base...: make or update the one .wim that holds every SDIO pack unpacked (DriverService.UpdateBase),
    // tidy it, or open it as the pack window's source. What an update would do is shown as soon as both fields are filled.
    sealed class BaseForm : Form
    {
        static string T(string ko) { return Lang.T(ko); }

        readonly TextBox _sdio = new TextBox(), _wim = new TextBox(), _log = new TextBox();
        readonly Button _pickSdio = new Button(), _pickWim = new Button();
        readonly WbButton _run = new WbButton(WbButton.Look.Accent), _tidy = new WbButton(), _open = new WbButton(), _close = new WbButton();
        readonly CheckBox _dropGone = new CheckBox { AutoSize = true, Enabled = false };
        readonly ProgressBar _bar = new ProgressBar { Dock = DockStyle.Fill };
        readonly Label _state = new Label { AutoSize = true };
        readonly ToolTip _tips = new ToolTip();
        readonly Dot _dot;
        readonly Action<string> _openSource;
        BasePlan _plan;
        bool _busy;
        volatile bool _stop;
        int _asked;   // the last check started: an older one's answer is dropped

        public BaseForm(Action<string> openSource)
        {
            _openSource = openSource;
            Text = "PackLoom - SDIO base";
            Font = SystemFonts.MessageBoxFont;
            float k = DeviceDpi / 96f;
            Func<int, int> px = n => (int)(n * k);
            ClientSize = new Size(px(760), px(480));
            MinimumSize = new Size(px(620), px(400));
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(px(16)) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var about = new Label
            {
                Text = T("SDIO 팩을 모두 풀어 WIM 하나에 담아 둡니다. 이 WIM을 소스로 쓰면 드라이버팩을 만들 때 팩을 푸는 시간이 거의 들지 않습니다. SDIO를 업데이트한 뒤에는 새 팩과 바뀐 팩만 다시 넣습니다. 미리 풀어 둔 팩 폴더도 쓸 수 있으며, 그 폴더는 읽기만 합니다."),
                AutoSize = true, Dock = DockStyle.Fill, ForeColor = Dark.Muted, Margin = new Padding(3, 0, 3, px(12))
            };
            Action<int, Control, Control, Control> row = (r, a, b, c) => { grid.Controls.Add(a, 0, r); grid.Controls.Add(b, 1, r); if (c != null) grid.Controls.Add(c, 2, r); };
            Func<string, Label> caption = s => new Label { Text = s, AutoSize = true, Anchor = AnchorStyles.Left };
            grid.Controls.Add(about, 0, 0);
            grid.SetColumnSpan(about, 3);
            _sdio.Anchor = _wim.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _sdio.AccessibleName = T("SDIO 폴더");
            _wim.AccessibleName = T("base WIM 파일");
            _sdio.Text = DriverService.SdioFolder;
            _wim.Text = DriverService.BaseWim;
            row(1, caption(T("SDIO 폴더")), _sdio, _pickSdio);
            row(2, caption(T("base WIM 파일")), _wim, _pickWim);
            Setup(_pickSdio, T("폴더..."), () =>
            {
                var d = Dark.PickFolder(this, T("SDIO 폴더 (drivers 폴더가 있는 곳) 또는 풀어 둔 팩 폴더들이 있는 곳"), DriverService.BrowseStart(Field(_sdio)));
                if (d != null) _sdio.Text = d;
            });
            Setup(_pickWim, T("파일..."), () =>
            {
                string now = Field(_wim);
                using (var f = new SaveFileDialog { Title = T("base WIM 파일 (있는 것을 고르면 이어서 씁니다)"), Filter = "WIM (*.wim)|*.wim", OverwritePrompt = false,
                                                    FileName = now.Length > 0 ? Path.GetFileName(now) : "SDIO.wim", InitialDirectory = DriverService.BrowseStart(now) })
                    if (f.ShowDialog(this) == DialogResult.OK) _wim.Text = f.FileName;
            });
            _dropGone.Margin = new Padding(3, px(10), 3, 0);
            grid.Controls.Add(_dropGone, 1, 3);
            grid.SetColumnSpan(_dropGone, 2);

            var state = Dark.Row(2);
            state.ColumnStyles[1] = new ColumnStyle(SizeType.Percent, 100);
            state.Margin = new Padding(0, px(14), 0, px(6));
            _dot = new Dot { Size = new Size(px(8), px(8)), Anchor = AnchorStyles.Left, Margin = new Padding(3, 0, px(8), 0) };
            _state.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            state.Controls.Add(_dot, 0, 0);
            state.Controls.Add(_state, 1, 0);
            grid.Controls.Add(state, 0, 4);
            grid.SetColumnSpan(state, 3);
            _bar.Height = px(8);
            grid.Controls.Add(_bar, 0, 5);
            grid.SetColumnSpan(_bar, 3);
            _log.Multiline = _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.Dock = DockStyle.Fill;
            _log.AccessibleName = T("로그");
            _log.Margin = new Padding(3, px(10), 3, 0);
            grid.Controls.Add(_log, 0, 6);
            grid.SetColumnSpan(_log, 3);
            for (int i = 0; i < 6; i++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Setup(_run, T("만들기"), () => Work(true));
            Setup(_tidy, T("WIM 정리"), () => Work(false));
            _tips.SetToolTip(_tidy, T("바뀐 팩의 옛 파일이 남은 WIM을 새로 써서 줄입니다. WIM만큼의 빈 공간이 필요합니다."));
            Setup(_open, T("소스로 열기"), () => { _openSource(_plan.Wim); Close(); });
            Setup(_close, T("닫기"), () => { if (_busy) Stop(); else Close(); });
            CancelButton = _close;
            Controls.Add(grid);
            Controls.Add(Dark.ButtonBar(k, _run, _tidy, _open, _close));
            _sdio.TextChanged += delegate { Check(); };
            _wim.TextChanged += delegate { Check(); };
            Dark.Apply(this);
            Show(null, "", false);
            Shown += delegate { Check(); };
            FormClosing += (s, e) => { if (_busy) { e.Cancel = true; Stop(); } };   // what is done is kept; closes when asked again
        }

        static void Setup(Button b, string text, Action onClick) { b.Text = text; b.AutoSize = true; b.Click += delegate { onClick(); }; }
        static string Field(TextBox b) { return b.Text.Trim().Trim('"'); }
        void Log(string text) { _log.AppendText(string.Format("[{0:HH:mm:ss}] {1}\r\n", DateTime.Now, text)); }

        void Stop()
        {
            _stop = true;
            _close.Enabled = false;
            _close.Text = T("멈추는 중...");
        }

        // The plan (null: none yet, or a problem) and the buttons that go with it.
        void Show(BasePlan plan, string text, bool problem)
        {
            _plan = plan;
            _dot.Failed = problem;
            _state.Text = text;
            bool exists = plan != null && File.Exists(plan.Wim);
            _run.Text = exists ? T("업데이트") : T("만들기");
            _dropGone.Text = string.Format(T("SDIO 폴더에 없는 팩도 WIM에서 빼기 ({0}개)"), plan == null ? 0 : plan.Gone.Count);
            _dropGone.Enabled = !_busy && plan != null && plan.Gone.Count > 0;
            if (!_dropGone.Enabled && !_busy) _dropGone.Checked = false;
            _run.Enabled = !_busy && plan != null && !(plan.Nothing && plan.Gone.Count == 0);
            _tidy.Enabled = _open.Enabled = !_busy && exists;
            if (plan != null) _tips.SetToolTip(_dropGone, string.Join("\n", plan.Gone.Take(25)) + (plan.Gone.Count > 25 ? "\n..." : ""));
        }

        // What an update would do, as the fields change. ending: a finished job's result, shown before it.
        async void Check(string ending = "", bool problem = false)
        {
            if (_busy) return;
            int ask = ++_asked;
            string sdio = Field(_sdio), wim = Field(_wim);
            Show(null, "", false);
            if (ending.Length == 0) await Task.Delay(300);   // typing
            if (ask != _asked || IsDisposed) return;
            if (sdio.Length == 0 || wim.Length == 0) { Show(null, T("SDIO 폴더와 만들 WIM 파일을 고르세요."), false); return; }
            if (!Directory.Exists(sdio)) { Show(null, T("SDIO 폴더가 없습니다: ") + sdio, true); return; }
            if (!wim.EndsWith(".wim", StringComparison.OrdinalIgnoreCase) || !Path.IsPathRooted(wim)) { Show(null, T("WIM 파일은 .wim으로 끝나는 전체 경로로 적으세요."), true); return; }
            _state.Text = ending + T("SDIO 팩과 WIM을 비교하는 중...");
            BasePlan plan = null;
            string failed = null;
            try { plan = await Task.Run(() => DriverService.PlanBase(sdio, wim)); }
            catch (Exception ex) { failed = ex.Message; }
            if (ask != _asked || IsDisposed) return;
            if (failed != null) { Show(null, ending + failed, true); return; }
            string size = File.Exists(plan.Wim) ? string.Format(" · WIM {0:0.0} GB", new FileInfo(plan.Wim).Length / 1e9) : "";
            Show(plan, ending + (plan.Nothing ? string.Format(T("최신입니다: 팩 {0}개"), plan.Same)
                                 : plan.New.Count + plan.Changed.Count == 0 ? T("팩은 최신이고 색인만 만들면 됩니다.")
                                 : string.Format(T("새 팩 {0}개, 바뀐 팩 {1}개, 그대로 {2}개"), plan.New.Count, plan.Changed.Count, plan.Same)) + size, problem);
        }

        async void Work(bool update)
        {
            var plan = _plan;
            bool drop = _dropGone.Checked;
            DriverService.SdioFolder = Field(_sdio);
            DriverService.BaseWim = Field(_wim);
            try { DriverService.SaveSettings(DriverService.SettingsFile); }
            catch (Exception ex) { Log(T("설정을 저장하지 못했습니다(이번 실행에만 적용): ") + ex.Message); }
            _busy = true;
            _stop = false;
            foreach (var c in new Control[] { _sdio, _wim, _pickSdio, _pickWim, _dropGone, _run, _tidy, _open }) c.Enabled = false;
            if (update) _close.Text = T("중단");
            else _close.Enabled = false;   // writing the WIM again can't stop halfway
            _tips.SetToolTip(_close, update ? T("지금 풀고 있는 팩까지 넣고 멈춥니다. 다음에 이어서 할 수 있습니다.") : "");
            Action<string, int> at = (text, percent) => BeginInvoke((Action)(() =>
            {
                _state.Text = text + (percent >= 0 ? " " + percent + "%" : "");
                _bar.Style = percent >= 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
                if (percent >= 0) _bar.Value = Math.Min(100, percent);
            }));
            string ending;
            bool problem = false;
            var time = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (update)
                {
                    int failed = await Task.Run(() => DriverService.UpdateBase(plan, drop, () => _stop, at, line => BeginInvoke((Action)(() => Log(line)))));
                    problem = failed > 0;
                    ending = failed > 0 ? string.Format(T("팩 {0}개를 넣지 못했습니다(로그 참고). "), failed) : _stop ? T("멈췄습니다. ") : T("끝났습니다. ");
                }
                else
                {
                    long before = new FileInfo(plan.Wim).Length;
                    await Task.Run(() => DriverService.CompactBase(plan.Wim, at));
                    ending = string.Format(T("정리했습니다: {0:0.0} GB 줄었습니다. "), (before - new FileInfo(plan.Wim).Length) / 1e9);
                }
            }
            catch (Exception ex) { problem = true; ending = T("하지 못했습니다: ") + ex.Message + " "; }
            Log(ending + string.Format(T("(걸린 시간 {0})"), time.Elapsed.ToString(@"h\:mm\:ss")));
            _busy = false;
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Value = 0;
            foreach (var c in new Control[] { _sdio, _wim, _pickSdio, _pickWim, _close }) c.Enabled = true;
            _close.Text = T("닫기");
            _tips.SetToolTip(_close, "");
            Check(ending, problem);
        }
    }
}
