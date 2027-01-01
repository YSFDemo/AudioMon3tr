using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioMon3tr
{
    public partial class MainForm : Form
    {
        private CheckBox _chkLyricsBar;
        private CheckBox _chkLitePanel;
        private CheckBox _chkTaskbar;
        private ComboBox _cboTbPos;
        private ComboBox _cboTbSource;
        private Button _btnFluentSettings;
        private CheckBox _chkTbControls, _chkTbViz, _chkTbScroll, _chkTbBlur, _chkTbHideIdle;
        private TabPage BuildDlcTab()
        {
            var page = new TabPage("DLC") { Padding = new Padding(8) };
            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 18,
                Padding = new Padding(10, 12, 10, 8)
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int i = 0; i < 17; i++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            int r = 0;
            _chkDlcEnabled = new CheckBox
            {
                Text = "启用「旋钮接管」DLC（按热键进入接管模式，用鼠标调音量）",
                Checked = _settings.DlcEnabled,
                AutoSize = true,
                Margin = new Padding(3, 8, 3, 3)
            };
            grid.Controls.Add(_chkDlcEnabled, 0, r);
            grid.SetColumnSpan(_chkDlcEnabled, 3);
            r++;

            grid.Controls.Add(DlcLabel("接管热键"), 0, r);
            _txtDlcKey = new TextBox { Dock = DockStyle.Fill, Text = _settings.DlcHotkey ?? "", Margin = new Padding(3, 5, 3, 4) };
            _txtDlcKey.KeyDown += DlcKey_KeyDown;
            grid.Controls.Add(_txtDlcKey, 1, r);
            _btnDlcRecord = new Button { Text = "录制", Dock = DockStyle.Fill, Margin = new Padding(6, 4, 3, 4) };
            _btnDlcRecord.Click += (s2, e2) =>
            {
                _dlcRecording = !_dlcRecording;
                _btnDlcRecord.Text = _dlcRecording ? "按组合键…" : "录制";
                if (_dlcRecording) _txtDlcKey.Focus();
            };
            grid.Controls.Add(_btnDlcRecord, 2, r);
            r++;

            grid.Controls.Add(DlcLabel("音量驱动"), 0, r);
            _cboDlcPath = new ComboBox { Dock = DockStyle.Left, Width = 260, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 5, 3, 4) };
            _cboDlcPath.Items.Add("发音量键（FluentFlyout 原生路径，最跟手）");
            _cboDlcPath.Items.Add("直接改音量端点（精确 1%，条可能略滞后）");
            _cboDlcPath.SelectedIndex = _settings.DlcUseKeys ? 0 : 1;
            grid.Controls.Add(_cboDlcPath, 1, r);
            grid.Controls.Add(DlcHint("跟手就选第一项；要 1% 精度就选第二项"), 2, r);
            r++;

            grid.Controls.Add(DlcLabel("滚轮每格"), 0, r);
            _numDlcStep = new NumericUpDown
            {
                Minimum = 1, Maximum = 20, Value = Math.Max(1, Math.Min(20, _settings.DlcWheelStep)),
                Dock = DockStyle.Left, Width = 80, Margin = new Padding(3, 5, 3, 4)
            };
            grid.Controls.Add(_numDlcStep, 1, r);
            grid.Controls.Add(DlcHint("单位 %，一格滚轮调多少"), 2, r);
            r++;

            grid.Controls.Add(DlcLabel("微调灵敏度"), 0, r);
            _numDlcPx = new NumericUpDown
            {
                Minimum = 2, Maximum = 100, Value = Math.Max(2, Math.Min(100, _settings.DlcFinePx)),
                Dock = DockStyle.Left, Width = 80, Margin = new Padding(3, 5, 3, 4)
            };
            grid.Controls.Add(_numDlcPx, 1, r);
            grid.Controls.Add(DlcHint("鼠标上下移动多少像素 = 1%"), 2, r);
            r++;

            grid.Controls.Add(DlcLabel("按住判定"), 0, r);
            _numDlcHold = new NumericUpDown
            {
                Minimum = 0, Maximum = 1000, Increment = 50,
                Value = Math.Max(0, Math.Min(1000, _settings.DlcHoldMs)),
                Dock = DockStyle.Left, Width = 80, Margin = new Padding(3, 5, 3, 4)
            };
            grid.Controls.Add(_numDlcHold, 1, r);
            grid.Controls.Add(DlcHint("按住超过多少毫秒才接管（0=按下立刻接管），松开就退出"), 2, r);
            r++;

            grid.Controls.Add(new Label { Text = "", AutoSize = true }, 0, r);
            _chkDlcFxSync = new CheckBox
            {
                Text = "接管时让 FluentFlyout 的音量条跟着弹（它显示后会实时跟随音量变化）",
                Checked = _settings.DlcFxSync,
                AutoSize = true,
                Margin = new Padding(3, 8, 3, 3)
            };
            grid.Controls.Add(_chkDlcFxSync, 1, r);
            grid.SetColumnSpan(_chkDlcFxSync, 2);
            r++;

            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
            var btnTest = new Button { Text = "试一下接管", Size = new Size(130, 32), Margin = new Padding(3, 6, 8, 0) };
            btnTest.Click += (s2, e2) =>
            {
                SaveDlcSettings();
                if (_dlc != null) { _dlc.Enter(); }
                else Report("先填好热键并勾选启用", true);
            };
            var btnSave = new Button { Text = "保存设置", Size = new Size(110, 32), Margin = new Padding(3, 6, 3, 0) };
            btnSave.Click += (s2, e2) => { SaveDlcSettings(); SaveAndApply(true); };
            flow.Controls.Add(btnTest);
            flow.Controls.Add(btnSave);
            grid.Controls.Add(flow, 0, r);
            grid.SetColumnSpan(flow, 3);
            r++;

            var info = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = page.BackColor,
                ScrollBars = ScrollBars.Vertical,
                Text =
                    "这个 DLC 做的事：" + "\r\n" +
                    "  1) **按住**热键（超过「按住判定」时间）→ 进入接管，右下角弹一张和切换音频一样的提示卡片；**松开热键 → 退出**；" + "\r\n" +
                    "  2) 鼠标滚轮上下 = 按步长调音量；按住鼠标左键上下移动 = 微调（每 N 像素 1%）；" + "\r\n" +
                    "  3) 鼠标右键也能立刻退出接管。" + "\r\n" + "\r\n" +
                    "接管期间的鼠标滚轮/左键/右键会被程序吃掉，不会漏给下面的窗口。" + "\r\n" +
                    "音量数值由 FluentFlyout 自己的音量条显示（就是它那个 Fluent 滑条），程序不再自绘界面。" + "\r\n" +
                    "FluentFlyout 没有对外端口/管道，它的旋钮本质是改系统音量端点，所以直接改端点就等于走它同一条路；" + "\r\n" +
                    "已实测：它的音量条在显示状态下会实时跟随端点变化。"
            };
            // ---- 任务栏歌词条（滚轮调音）----
            _chkLyricsBar = new CheckBox
            {
                Text = "任务栏歌词条（贴任务栏显示歌名/歌词；鼠标停在上面滚轮 = 调音量）",
                Checked = _settings.LyricsWidget,
                AutoSize = true,
                Margin = new Padding(3, 6, 3, 3)
            };
            _chkLyricsBar.CheckedChanged += (s2, e2) =>
            {
                ToggleLyricsWidget(_chkLyricsBar.Checked);
            };
            grid.Controls.Add(_chkLyricsBar, 0, r);
            grid.SetColumnSpan(_chkLyricsBar, 3);

            _chkLitePanel = new CheckBox
            {
                Text = "FxSound 风格迷你面板（左边预设 / 右边输出设备，滚轮调音量）",
                Checked = _settings.LitePanel,
                AutoSize = true,
                Margin = new Padding(3, 4, 3, 3)
            };
            _chkLitePanel.CheckedChanged += (s2, e2) => ToggleLitePanel(_chkLitePanel.Checked);
            grid.Controls.Add(_chkLitePanel, 0, r + 1);
            grid.SetColumnSpan(_chkLitePanel, 3);

            _chkTaskbar = new CheckBox
            {
                Text = "任务栏媒体控件（贴在任务栏上：封面/歌名/上一首·播放·下一首，滚轮调音量）",
                Checked = _settings.TaskbarWidget,
                AutoSize = true,
                Margin = new Padding(3, 4, 3, 3)
            };
            _chkTaskbar.CheckedChanged += (s2, e2) => { if (_widgetUiSync) return; ToggleTaskbarWidget(_chkTaskbar.Checked); };
            grid.Controls.Add(_chkTaskbar, 0, r + 2);
            grid.SetColumnSpan(_chkTaskbar, 3);

            // ---- 任务栏控件样式（照抄 FluentFlyout 的设置项）----
            grid.Controls.Add(DlcLabel("控件位置"), 0, r + 3);
            _cboTbPos = new ComboBox { Dock = DockStyle.Left, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 5, 3, 4) };
            _cboTbPos.Items.AddRange(new object[] { "贴左边", "居中", "贴右边（推荐）" });
            _cboTbPos.SelectedIndex = Math.Max(0, Math.Min(2, _settings.TbPos));
            _cboTbPos.SelectedIndexChanged += (s2, e2) =>
            {
                _settings.TbPos = _cboTbPos.SelectedIndex;
                try { Config.Save(_configPath, _items, _settings); } catch { }
                ApplyTaskbarWidgetOptions();
            };
            grid.Controls.Add(_cboTbPos, 1, r + 3);

            var styleRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
            _chkTbControls = new CheckBox { Text = "控制按钮", Checked = _settings.TbControls, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
            _chkTbViz = new CheckBox { Text = "音频条", Checked = _settings.TbVisualizer, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
            _chkTbScroll = new CheckBox { Text = "歌名滚动", Checked = _settings.TbScrolling, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
            _chkTbBlur = new CheckBox { Text = "背景底（不勾=全透明）", Checked = _settings.TbBlur, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
            _chkTbHideIdle = new CheckBox { Text = "静默时隐藏", Checked = _settings.TbHideWhenIdle, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
            foreach (CheckBox c in new CheckBox[] { _chkTbControls, _chkTbViz, _chkTbScroll, _chkTbBlur, _chkTbHideIdle })
            {
                c.CheckedChanged += (s2, e2) =>
                {
                    _settings.TbControls = _chkTbControls.Checked;
                    _settings.TbVisualizer = _chkTbViz.Checked;
                    _settings.TbScrolling = _chkTbScroll.Checked;
                    _settings.TbBlur = _chkTbBlur.Checked;
                    _settings.TbHideWhenIdle = _chkTbHideIdle.Checked;
                    try { Config.Save(_configPath, _items, _settings); } catch { }
                    ApplyTaskbarWidgetOptions();
                };
                styleRow.Controls.Add(c);
            }
            grid.Controls.Add(styleRow, 2, r + 3);

            grid.Controls.Add(DlcLabel("小组件来源"), 0, r + 4);
            _cboTbSource = new ComboBox { Dock = DockStyle.Left, Width = 260, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 5, 3, 4) };
            _cboTbSource.Items.AddRange(new object[] { "内置（本程序自带，推荐）", "外部 FluentFlyout" });
            _cboTbSource.SelectedIndex = Math.Max(0, Math.Min(1, _settings.TbSource));
            _cboTbSource.SelectedIndexChanged += (s2, e2) =>
            {
                _settings.TbSource = _cboTbSource.SelectedIndex;
                try { Config.Save(_configPath, _items, _settings); } catch { }
                if (_settings.TaskbarWidget)
                {
                    ToggleTaskbarWidget(false);
                    ToggleTaskbarWidget(true);
                }
            };
            grid.Controls.Add(_cboTbSource, 1, r + 4);

            _btnFluentSettings = new Button { Text = "打开 FluentFlyout 设置", Dock = DockStyle.Fill, Margin = new Padding(6, 4, 3, 4) };
            _btnFluentSettings.Click += (s2, e2) => OpenFluentFlyoutSettings();
            grid.Controls.Add(_btnFluentSettings, 2, r + 4);

            grid.Controls.Add(info, 0, r + 5);
            grid.SetColumnSpan(info, 3);

            page.Controls.Add(grid);
            return page;
        }

        private static Label DlcLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 0) };
        }

        private static Label DlcHint(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Color.Gray, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 0) };
        }

        private void DlcKey_KeyDown(object sender, KeyEventArgs e)
        {
            if (!_dlcRecording) return;
            if (e.KeyCode == Keys.Escape)
            {
                // Esc = 取消录制（千万别把 Esc 记成全局热键，那会把全系统的 Esc 抢走）
                _dlcRecording = false;
                _btnDlcRecord.Text = "录制";
                e.SuppressKeyPress = true;
                e.Handled = true;
                return;
            }
            string s = HotkeyUtil.FromKeyEvent(e.KeyData);
            if (string.IsNullOrEmpty(s)) return;
            _txtDlcKey.Text = s;
            _dlcRecording = false;
            _btnDlcRecord.Text = "录制";
            e.SuppressKeyPress = true;
            e.Handled = true;
        }

        private void SaveDlcSettings()
        {
            _settings.DlcEnabled = _chkDlcEnabled.Checked;
            _settings.DlcHotkey = _txtDlcKey.Text.Trim();
            _settings.DlcWheelStep = (int)_numDlcStep.Value;
            _settings.DlcFinePx = (int)_numDlcPx.Value;
            _settings.DlcFxSync = _chkDlcFxSync.Checked;
            _settings.DlcHoldMs = (int)_numDlcHold.Value;
            _settings.DlcUseKeys = _cboDlcPath.SelectedIndex == 0;
            FxSound.ExitWhenOff = _settings.FxExitWhenOff;
            RebuildDlc();
        }

        private void DisposeDlc()
        {
            if (_dlc == null) return;
            try { _dlc.Dispose(); } catch { }
            _dlc = null;
        }

        private void RebuildDlc()
        {
            DisposeDlc();
            if (!_settings.DlcEnabled || string.IsNullOrEmpty(_settings.DlcHotkey)) return;
            var spec = HotkeyUtil.Parse(_settings.DlcHotkey);
            if (!spec.Ok)
            {
                Log.Write("DLC 热键无效 [" + _settings.DlcHotkey + "]: " + spec.Error);
                return;
            }
            // 单键（比如 Esc）也允许用——调试方便；只提醒一下风险，不拦
            bool hasMod = (spec.Modifiers & (HotkeyUtil.MOD_CONTROL | HotkeyUtil.MOD_ALT | HotkeyUtil.MOD_SHIFT | HotkeyUtil.MOD_WIN)) != 0;
            bool isFunc = spec.Vk >= 0x70 && spec.Vk <= 0x87;      // F1 ~ F24
            if (!hasMod && !isFunc)
                Log.Write("DLC 热键是单键 [" + _settings.DlcHotkey + "]：按住超过判定时间会接管；这个按键本身仍会照常传给其它程序");
            _dlc = new DlcController(_settings.DlcHotkey, _settings.DlcWheelStep, _settings.DlcFinePx,
                                     _settings.DlcFxSync, _settings.DlcHoldMs, _settings.DlcUseKeys,
                                     msg => Ui(() => Report(msg, false)));
            Log.Write("DLC: 已就绪（热键 " + _settings.DlcHotkey + "，按住 " + _settings.DlcHoldMs + "ms 接管，松开退出，驱动=" + (_settings.DlcUseKeys ? "音量键" : "端点") + "）");
        }
    }
}
