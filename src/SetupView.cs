using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DrvInstaller
{
    // drvsetup's two views share the scan, ticks, progress and install path in MainForm.
    sealed partial class MainForm
    {
        readonly WbButton _modeButton = new WbButton();
        Panel _setupHost;
        Control _setupToolbar, _dashboard, _quick;
        WbButton _quickInstall, _showList;
        Label _headline, _breakdown, _overview;
        bool _simple;
        int _category = -1;
        readonly WbMetric[] _cards = new WbMetric[4];
        readonly WbButton[] _tabs = new WbButton[3];

        void BuildSetupView(TableLayoutPanel center, TableLayoutPanel body, Control search, Control inspector, Func<int,int> px)
        {
            _setupHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            var dashboard = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
            dashboard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dashboard.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _dashboard = dashboard;
            _setupHost.Controls.Add(dashboard);
            dashboard.Controls.Add(body, 0, 1);
            Setup(_modeButton, T("간편 모드"), () => SwitchView(!_simple));
            var toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
            _setupToolbar = toolbar;
            toolbar.RowStyles.Add(new RowStyle(SizeType.Absolute, px(82)));
            toolbar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Margin = new Padding(px(11), px(14), px(11), px(4)) };
            var names = new[] { T("신규 설치"), T("변경 권장"), T("유지"), T("미발견") };
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                var card = _cards[i] = new WbMetric { Index = i, Text = names[i], Count = -1, Margin = new Padding(px(5), 0, px(5), 0) };
                card.Click += delegate { FilterSetup(NeedKey, index); };
                cards.Controls.Add(card, i, 0);
            }
            toolbar.Controls.Add(cards, 0, 0);
            var tabs = Dark.Row(5);
            tabs.Padding = new Padding(px(13), px(6), px(13), px(6));
            tabs.ColumnStyles[3] = new ColumnStyle(SizeType.Percent, 100);
            var keys = new[] { NeedKey, AllKey, ProblemKey };
            var labels = new[] { T("설치 대상"), T("모든 장치"), T("문제 장치") };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                var tab = _tabs[i] = new WbButton(WbButton.Look.Segment) { Text = labels[i], Anchor = AnchorStyles.Left, Px = 32 };
                tab.Click += delegate { FilterSetup(key, -1); };
                tabs.Controls.Add(tab, i, 0);
            }
            tabs.Controls.Add(search, 4, 0);
            toolbar.Controls.Add(tabs, 0, 1);
            dashboard.Controls.Add(toolbar, 0, 0);
            var details = new WbButton(WbButton.Look.Ghost) { Anchor = AnchorStyles.Left, Margin = new Padding(px(12), 0, 0, 0) };
            body.Controls.Add(inspector, 2, 0);
            inspector.Visible = false;
            Setup(details, T("선택한 장치 상세 정보") + "  ▸", () =>
            {
                bool open = !inspector.Visible;
                inspector.Visible = open;
                body.ColumnStyles[2].Width = open ? px(330) : 0;
                details.Text = T("선택한 장치 상세 정보") + (open ? "  ◂" : "  ▸");
            });
            center.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            center.Controls.Add(details, 0, 2);
            _devices.Columns[1].Text = T("현재 버전");
            _devices.Columns[2].Text = T("설치할 버전");
            _devices.Columns[3].Text = T("상태");
            _devices.Resize += delegate { FitSetupColumns(); };
            _devices.ColumnWidthChanging += (s, e) =>
            {
                if (!_advanced && e.ColumnIndex == 4) { e.NewWidth = 0; e.Cancel = true; }
            };
            FitSetupColumns();

            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Margin = Padding.Empty };
            _quick = page;
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            for (int i = 1; i <= 6; i++) page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            _headline = new Label { AutoSize = true, Font = Wb.Ui(this, 28, FontStyle.Bold) };
            _breakdown = new Label { AutoSize = true, Font = Wb.Ui(this, 17), ForeColor = Dark.Info };
            _overview = new Label { AutoSize = true, ForeColor = Dark.Muted };
            _quickInstall = new WbButton(WbButton.Look.Accent) { Px = 54, MinimumSize = new Size(px(280), 0) };
            _showList = new WbButton(WbButton.Look.Ghost);
            Setup(_quickInstall, T("드라이버 설치"), () => { if (NothingLeft()) CloseOrReboot(); else Install(); });
            Setup(_showList, T("설치 목록 보기"), () => { SwitchView(false); FilterSetup(NeedKey, -1); _search.Clear(); });
            var mark = new Panel { Size = new Size(px(96), px(96)) };
            mark.Paint += (s,e) =>
            {
                var g = e.Graphics;
                Wb.Box(g, mark.ClientRectangle, px(48), Dark.RowSel, Dark.Border);
                WbMetric.DrawMark(g, UseWaitCursor || _previewedSource == null ? 1 : _ticked.Count > 0 ? 0 : 2,
                         px(24), px(24), px(48), Dark.Info);
            };
            _headline.TextChanged += delegate { mark.Invalidate(); };
            _headline.MaximumSize = new Size(px(690), 0);
            _headline.TextAlign = ContentAlignment.MiddleCenter;
            int row = 1;
            foreach (Control c in new Control[] { mark, _headline, _breakdown, _quickInstall, _showList, _overview })
            {
                c.Anchor = AnchorStyles.None;
                c.Margin = new Padding(0, px(c == _quickInstall ? 22 : 8), 0, px(6));
                page.Controls.Add(c, 0, row++);
            }
            page.Resize += delegate
            {
                mark.Visible = page.ClientSize.Height >= px(400);
                _overview.Visible = page.ClientSize.Height >= px(235);
            };
            page.Visible = false;
            _setupHost.Controls.Add(page);
        }

        void SwitchView(bool simple)
        {
            if (UseWaitCursor) return;
            if (simple && _advanced) ToggleAdvanced();
            _simple = simple;
            _dashboard.Visible = _advancedBtn.Visible = _install.Visible = !simple;
            _quick.Visible = simple;
            _modeButton.Text = simple ? T("관리 모드") : T("간편 모드");
            RefreshSimple();
        }

        void ToggleAdvanced()
        {
            _advanced = !_advanced;
            _advancedBtn.Text = _advanced ? T("간단히 ◂") : T("고급 ▸");
            _all.Visible = _advanced;
            if (!_advanced) _all.Checked = false;
            _devices.Columns[2].Text = _advanced ? T("고른 드라이버") : T("설치할 버전");
            FitSetupColumns();
            FillDevices();
        }

        void FitSetupColumns()
        {
            int width = Math.Max(_devices.ClientSize.Width - 2, (int)(690 * Wb.K(this)));
            int version = width / 5, status = width / 5;
            _devices.Columns[0].Width = width - version * 2 - status;
            _devices.Columns[1].Width = version;
            _devices.Columns[2].Width = _advanced ? (int)(330 * Wb.K(this)) : version;
            _devices.Columns[3].Width = status;
            _devices.Columns[4].Width = _advanced ? (int)(300 * Wb.K(this)) : 0;
        }

        void FilterSetup(string key, int category)
        {
            _navKey = key;
            _category = category;
            FillDevices();
        }

        int Category(DeviceInfo d)
        {
            DriverChoice c;
            InstallProgress step;
            if (_steps.TryGetValue(d, out step) && step.Step == InstallStep.Done) return 2;
            if (_choices.TryGetValue(d, out c)) return !c.Install ? 2 : d.DriverInf == null ? 0 : 1;
            return d.HasProblem || NoDriver(d) ? 3 : 2;
        }

        Func<DeviceInfo, bool> SetupFilter()
        {
            if (_category >= 0 && _previewedSource != null) return d => Category(d) == _category;
            if (_navKey == AllKey) return d => true;
            if (_navKey == ProblemKey) return d => d.HasProblem;
            return d => _ticked.Contains(d) || Category(d) < 2 || (_previewedSource == null && d.HasProblem);
        }

        string SetupDecision(DeviceInfo d, DriverChoice c)
        {
            if (_previewedSource == null) return Status(d);
            if (c == null) return Category(d) == 3 ? T("미발견") : Status(d);
            if (!c.Install || _tried.ContainsKey(TriedKey(c))) return Verdict(c);
            if (d.DriverInf == null) return T("신규 설치");
            return d.DriverVersion != null && c.Inf.Version > d.DriverVersion ? T("업데이트") : T("교체 권장");
        }

        Color[] SetupPill(ListViewItem item, int column)
        {
            var d = item.Tag as DeviceInfo;
            if (column != 3 || d == null || _previewedSource == null || _steps.ContainsKey(d)) return null;
            switch (Category(d))
            {
                case 0: return new[] { Dark.RowSel, Dark.Info };
                case 1: return new[] { Dark.WarnBack, Dark.WarnText };
                case 3: return new[] { Dark.Field, Dark.Bad };
                default: return null;
            }
        }

        void RefreshSetupView()
        {
            var counts = new int[4];
            foreach (var d in _scan) counts[Category(d)]++;
            foreach (var c in _cards)
            {
                c.Count = _previewedSource == null ? -1 : counts[c.Index];
                c.AccessibleName = c.Text + " " + (c.Count < 0 ? "—" : c.Count.ToString());
                c.Enabled = c.Count >= 0;
                c.Active = _category == c.Index;
                c.Invalidate();
            }
            _tabs[0].Set(_category < 0 && _navKey == NeedKey);
            _tabs[1].Set(_category < 0 && _navKey == AllKey);
            _tabs[2].Set(_category < 0 && _navKey == ProblemKey);
            RefreshSimple();
        }

        void RefreshSimple()
        {
            if (!_simple) return;
            bool ready = _previewedSource != null;
            _headline.Text = UseWaitCursor ? T("작업 중...") : !ready ? T("설정에서 드라이버 소스를 고르세요.") :
                _ticked.Count > 0 ? string.Format(T("장치 {0}개에 드라이버를 설치합니다"), _ticked.Count) :
                NothingLeft() ? T("설치할 장치가 없습니다.") : T("체크한 장치가 없습니다. 설치할 장치를 체크하세요.");
            int fresh = _ticked.Count(d => d.DriverInf == null);
            _breakdown.Text = ready ? string.Format(T("신규 설치 {0}개  ·  기존 드라이버 변경 {1}개"), fresh, _ticked.Count - fresh) : "";
            _overview.Text = ready ? string.Format(T("전체 장치 {0}개  ·  미발견 {1}개"), _scan.Count, _cards[3].Count) : "";
            _quickInstall.Text = NothingLeft() ? T("마침") : T("드라이버 설치");
            _quickInstall.Enabled = !UseWaitCursor && (NothingLeft() || _admin && _ticked.Count > 0);
            _showList.Enabled = !UseWaitCursor;
        }
    }
}
