using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// 「小组件」设置页：任务栏媒体小组件的全部选项。
    /// 布局参考 FluentFlyout 的「任务栏小组件」设置页（左侧标题 + 右侧控件 + 说明文字），
    /// 另外加了 FluentFlyout 没有的：自定义长度、任务栏位置、波浪宽度。
    /// </summary>
    public partial class MainForm
    {
        private CheckBox _wEnabled, _wControls, _wWave, _wScroll, _wHideIdle, _wPauseOverlay, _wCustomWidth, _wBg;
        private bool _widgetUiSync;   // 程序回填勾选时不要触发 ToggleTaskbarWidget
        private ComboBox _wPos, _wCtrlSide;
        private RadioButton _rbInner, _rbOuter, _rbWpf;
        private Label _lblSrcState;
        private Button _btnKillFluent;
        private Button _btnRestartFluent;
        private CheckBox _wOnTaskbar;
        private NumericUpDown _wWidth, _wWaveW, _wScrollSpeed, _wOpacity, _wOffsetX;
        private Label _wPreview;
        private Button _wApply, _wFluent;

        private TabPage BuildWidgetTab()
        {
            var page = new TabPage("小组件") { Padding = new Padding(8) };

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 23,
                Padding = new Padding(14, 12, 14, 10)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int i = 0; i < 23; i++) root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            int r = 0;
            var title = new Label
            {
                Text = "任务栏小组件",
                Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(3, 2, 3, 10)
            };
            root.Controls.Add(title, 0, r);
            root.SetColumnSpan(title, 3);
            r++;

            // 1) 启用
            _wEnabled = new CheckBox
            {
                Text = "启用任务栏小组件（显示在任务栏上：封面 / 歌名 / 控制键 / 音频波浪）",
                Checked = _settings.TaskbarWidget,
                AutoSize = true,
                Margin = new Padding(3, 6, 3, 3)
            };
            _wEnabled.CheckedChanged += (s, e) => { if (_widgetUiSync) return; ToggleTaskbarWidget(_wEnabled.Checked); SaveWidgetSettings(); };
            root.Controls.Add(_wEnabled, 0, r); root.SetColumnSpan(_wEnabled, 3);
            r++;

            // 2) 任务栏位置
            root.Controls.Add(Head("任务栏位置"), 0, r);
            _wPos = Combo(260, new[] { "贴左边", "居中", "贴右边（推荐）" }, _settings.TbPos);
            _wPos.SelectedIndexChanged += (s, e) => { _settings.TbPos = _wPos.SelectedIndex; SaveWidgetSettings(); };
            root.Controls.Add(_wPos, 1, r);
            root.Controls.Add(Note("小组件在任务栏上的水平位置"), 2, r);
            r++;

            // 是否占用任务栏（用户要求：可以不放任务栏里）
            root.Controls.Add(Head("放在任务栏"), 0, r);
            _wOnTaskbar = new CheckBox
            {
                Text = "贴进任务栏（取消 = 悬浮在任务栏上方，不占任务栏）",
                Checked = _settings.TbOnTaskbar,
                AutoSize = true,
                Margin = new Padding(3, 8, 3, 3)
            };
            _wOnTaskbar.CheckedChanged += (s, e) => { _settings.TbOnTaskbar = _wOnTaskbar.Checked; SaveWidgetSettings(); };
            root.Controls.Add(_wOnTaskbar, 1, r);
            root.SetColumnSpan(_wOnTaskbar, 2);
            r++;

            // 自定义位置像素（正=往左，负=往右挤）
            root.Controls.Add(Head("自定义位置"), 0, r);
            var offRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _wOffsetX = new NumericUpDown { Minimum = -300, Maximum = 600, Increment = 4, Value = Math.Max(-300, Math.Min(600, _settings.TbOffsetX)), Width = 90, Margin = new Padding(3, 6, 6, 3) };
            _wOffsetX.ValueChanged += (s2, e2) => { _settings.TbOffsetX = (int)_wOffsetX.Value; SaveWidgetSettings(); };
            offRow.Controls.Add(_wOffsetX);
            offRow.Controls.Add(new Label { Text = "px（正=往左，负=贴更紧）", AutoSize = true, Margin = new Padding(0, 10, 0, 0) });
            root.Controls.Add(offRow, 1, r);
            root.Controls.Add(Note("相对托盘左边界；换电脑/换分辨率都不跑偏"), 2, r);
            r++;

            // 透明度
            root.Controls.Add(Head("透明度"), 0, r);
            var opRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _wOpacity = new NumericUpDown { Minimum = 10, Maximum = 100, Increment = 5, Value = Math.Max(10, Math.Min(100, _settings.TbOpacity)), Width = 90, Margin = new Padding(3, 6, 6, 3) };
            _wOpacity.ValueChanged += (s2, e2) => { _settings.TbOpacity = (int)_wOpacity.Value; SaveWidgetSettings(); };
            opRow.Controls.Add(_wOpacity);
            opRow.Controls.Add(new Label { Text = "% （100=完全不透明）", AutoSize = true, Margin = new Padding(0, 10, 0, 0) });
            root.Controls.Add(opRow, 1, r);
            root.Controls.Add(Note("整条小组件（含文字/封面/波浪）的整体不透明度"), 2, r);
            r++;

            // 背景（默认全透明，勾了才加一层很淡的圆角底）
            root.Controls.Add(Head("背景"), 0, r);
            var bgRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _wBg = new CheckBox
            {
                Text = "加一层淡淡的圆角底",
                Checked = _settings.TbBlur,
                AutoSize = true,
                Margin = new Padding(3, 8, 3, 3)
            };
            _wBg.CheckedChanged += (s, e) => { _settings.TbBlur = _wBg.Checked; SaveWidgetSettings(); };
            bgRow.Controls.Add(_wBg);
            root.Controls.Add(bgRow, 1, r);
            root.Controls.Add(Note("不勾 = 背景完全透明，只有封面/歌名/控制键/波浪浮在壁纸上"), 2, r);
            r++;

            // 3) 自定义长度（FluentFlyout 没有，你要求的）
            root.Controls.Add(Head("自定义长度"), 0, r);
            var lenRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _wCustomWidth = new CheckBox { Text = "自定义", Checked = _settings.TbWidth > 0, AutoSize = true, Margin = new Padding(3, 8, 8, 3) };
            _wWidth = new NumericUpDown { Minimum = 200, Maximum = 900, Increment = 10, Value = _settings.TbWidth > 0 ? Math.Min(900, Math.Max(200, _settings.TbWidth)) : 420, Width = 90, Margin = new Padding(0, 6, 6, 3) };
            _wWidth.Enabled = _wCustomWidth.Checked;
            lenRow.Controls.Add(_wCustomWidth);
            lenRow.Controls.Add(_wWidth);
            lenRow.Controls.Add(new Label { Text = "px", AutoSize = true, Margin = new Padding(0, 10, 0, 0) });
            _wCustomWidth.CheckedChanged += (s, e) => { _wWidth.Enabled = _wCustomWidth.Checked; SaveWidgetSettings(); };
            _wWidth.ValueChanged += (s, e) => SaveWidgetSettings();
            root.Controls.Add(lenRow, 1, r);
            root.Controls.Add(Note("默认 420px；勾「自定义」后可调到 200~900px"), 2, r);
            r++;

            // 4) 控制按钮 + 位置
            root.Controls.Add(Head("控制按钮"), 0, r);
            var ctrlRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _wControls = new CheckBox { Text = "显示", Checked = _settings.TbControls, AutoSize = true, Margin = new Padding(3, 8, 10, 3) };
            _wCtrlSide = Combo(140, new[] { "波浪左边", "波浪右边" }, _settings.TbControlsRight ? 0 : 0);
            _wControls.CheckedChanged += (s, e) => { _settings.TbControls = _wControls.Checked; SaveWidgetSettings(); };
            _wCtrlSide.SelectedIndexChanged += (s, e) => { _settings.TbControlsRight = _wCtrlSide.SelectedIndex == 1; SaveWidgetSettings(); };
            ctrlRow.Controls.Add(_wControls);
            ctrlRow.Controls.Add(_wCtrlSide);
            root.Controls.Add(ctrlRow, 1, r);
            root.Controls.Add(Note("上一首 / 播放暂停 / 下一首"), 2, r);
            r++;

            // 5) 音频波浪
            root.Controls.Add(Head("音频波浪"), 0, r);
            var waveRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _wWave = new CheckBox { Text = "显示", Checked = _settings.TbVisualizer, AutoSize = true, Margin = new Padding(3, 8, 10, 3) };
            _wWaveW = new NumericUpDown { Minimum = 40, Maximum = 200, Increment = 5, Value = Math.Min(200, Math.Max(40, _settings.TbWaveWidth)), Width = 80, Margin = new Padding(0, 6, 6, 3) };
            _wWave.CheckedChanged += (s, e) => { _settings.TbVisualizer = _wWave.Checked; SaveWidgetSettings(); };
            _wWaveW.ValueChanged += (s, e) => { _settings.TbWaveWidth = (int)_wWaveW.Value; SaveWidgetSettings(); };
            waveRow.Controls.Add(_wWave);
            waveRow.Controls.Add(_wWaveW);
            waveRow.Controls.Add(new Label { Text = "px", AutoSize = true, Margin = new Padding(0, 10, 0, 0) });
            root.Controls.Add(waveRow, 1, r);
            root.Controls.Add(Note("实时音频电平，跟着声音跳动"), 2, r);
            r++;

            // 6) 标题
            root.Controls.Add(Head("歌名"), 0, r);
            _wScroll = new CheckBox { Text = "过长时滚动（不勾=显示省略号）", Checked = _settings.TbScrolling, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            _wScroll.CheckedChanged += (s, e) => { _settings.TbScrolling = _wScroll.Checked; SaveWidgetSettings(); };
            root.Controls.Add(_wScroll, 1, r);
            root.Controls.Add(Note("默认截断成「前缀…」，勾上则循环滚动"), 2, r);
            r++;

            // 7) 行为
            root.Controls.Add(Head("行为"), 0, r);
            var behRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _wHideIdle = new CheckBox { Text = "静默时隐藏", Checked = _settings.TbHideWhenIdle, AutoSize = true, Margin = new Padding(3, 8, 14, 3) };
            _wPauseOverlay = new CheckBox { Text = "暂停时变暗", Checked = _settings.TbPauseOverlay, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            _wHideIdle.CheckedChanged += (s, e) => { _settings.TbHideWhenIdle = _wHideIdle.Checked; SaveWidgetSettings(); };
            _wPauseOverlay.CheckedChanged += (s, e) => { _settings.TbPauseOverlay = _wPauseOverlay.Checked; SaveWidgetSettings(); };
            behRow.Controls.Add(_wHideIdle);
            behRow.Controls.Add(_wPauseOverlay);
            root.Controls.Add(behRow, 1, r);
            root.Controls.Add(Note("没有在播放时整条隐藏 / 暂停时降不透明度"), 2, r);
            r++;

            // 8) 来源：二选一（单选 + 图标），并做防双开
            root.Controls.Add(Head("小组件来源"), 0, r);
            var srcRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _rbInner = new RadioButton
            {
                Text = "自绘（旧版，无封面）",
                Checked = _settings.TbSource == 0,
                AutoSize = true,
                Image = MakeWidgetIcon(true),
                ImageAlign = ContentAlignment.MiddleLeft,
                TextAlign = ContentAlignment.MiddleLeft,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                Margin = new Padding(3, 6, 18, 3),
                Padding = new Padding(2, 0, 0, 0)
            };
            _rbOuter = new RadioButton
            {
                Text = "外部 FluentFlyout.exe",
                Checked = _settings.TbSource == 1,
                AutoSize = true,
                Image = MakeWidgetIcon(false),
                ImageAlign = ContentAlignment.MiddleLeft,
                TextAlign = ContentAlignment.MiddleLeft,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                Margin = new Padding(3, 6, 3, 3)
            };
            _rbWpf = new RadioButton
            {
                Text = "内置 FluentFlyout（WPF 嵌入，推荐）",
                Checked = _settings.TbSource == 2,
                AutoSize = true,
                Image = MakeWidgetIcon(true),
                ImageAlign = ContentAlignment.MiddleLeft,
                TextAlign = ContentAlignment.MiddleLeft,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                Margin = new Padding(3, 6, 3, 3)
            };
            _rbInner.CheckedChanged += (s2, e2) => { if (_rbInner.Checked && !_widgetUiSync) SwitchWidgetSource(0); };
            _rbOuter.CheckedChanged += (s2, e2) => { if (_rbOuter.Checked && !_widgetUiSync) SwitchWidgetSource(1); };
            _rbWpf.CheckedChanged += (s2, e2) => { if (_rbWpf.Checked && !_widgetUiSync) SwitchWidgetSource(2); };
            srcRow.Controls.Add(_rbInner);
            srcRow.Controls.Add(_rbWpf);
            srcRow.Controls.Add(_rbOuter);
            root.Controls.Add(srcRow, 1, r);
            root.SetColumnSpan(srcRow, 2);          // 三个单选横排，跨 1/2 两列，避免第三项被裁掉

            var flRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _wFluent = new Button { Text = "打开 FluentFlyout", AutoSize = true, Margin = new Padding(0, 4, 6, 4) };
            _wFluent.Click += (s2, e2) => OpenFluentFlyoutSettings();
            _btnKillFluent = new Button { Text = "结束外部实例", AutoSize = true, Margin = new Padding(0, 4, 3, 4) };
            _btnKillFluent.Click += (s2, e2) => KillFluentFlyout(true);
            _btnRestartFluent = new Button { Text = "重启外部 FluentFlyout", AutoSize = true, Margin = new Padding(0, 4, 3, 4) };
            _btnRestartFluent.Click += (s2, e2) => RestartFluentFlyout();
            flRow.Controls.Add(_wFluent);
            flRow.Controls.Add(_btnRestartFluent);
            flRow.Controls.Add(_btnKillFluent);
            root.Controls.Add(flRow, 1, r + 1);
            root.SetColumnSpan(flRow, 2);
            r += 2;

            // 防双开状态行
            root.Controls.Add(Head("运行状态"), 0, r);
            _lblSrcState = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(3, 10, 3, 3),
                ForeColor = Color.DimGray,
                Text = "检测中…"
            };
            root.Controls.Add(_lblSrcState, 1, r);
            root.SetColumnSpan(_lblSrcState, 2);
            r++;

            // 9) 预览 + 应用
            root.Controls.Add(Head("预览"), 0, r);
            _wPreview = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "",
                ForeColor = Color.DimGray
            };
            root.Controls.Add(_wPreview, 1, r);
            _wApply = new Button { Text = "应用并预览", Dock = DockStyle.Fill, Margin = new Padding(6, 4, 3, 4) };
            _wApply.Click += (s, e) =>
            {
                SaveWidgetSettings();
                if (!_settings.TaskbarWidget) { _wEnabled.Checked = true; }
                else { ToggleTaskbarWidget(false); ToggleTaskbarWidget(true); }
                RefreshWidgetPreview();
            };
            root.Controls.Add(_wApply, 2, r);
            r++;

            // 底部说明
            var info = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                ForeColor = Color.DimGray,
                Text = "说明：\r\n" +
                       "  · 小组件是**逐像素透明**的浮层，压在任务栏上方，不占任务栏空间；\r\n" +
                       "  · 鼠标停在上面：滚轮 = 调音量；点 ⏮▶⏭ = 上一首/播放暂停/下一首；按住空白处可拖动；\r\n" +
                       "  · 如果同时装了 FluentFlyout，请在「小组件来源」里二选一，否则两条会叠在一起；\r\n" +
                       "  · 「自定义长度」是 FluentFlyout 没有的额外项；「任务栏位置」对应它的 TaskbarWidgetPosition。"
            };
            root.Controls.Add(info, 0, r);
            root.SetColumnSpan(info, 3);

            page.Controls.Add(root);
            RefreshWidgetPreview();
            RefreshSourceState();
            return page;
        }

        private static Label Head(string t) => new Label
        {
            Text = t,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 10, 3, 3),
            ForeColor = Color.FromArgb(40, 40, 48)
        };

        private static Label Note(string t) => new Label
        {
            Text = t,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(6, 10, 3, 3),
            ForeColor = Color.Gray
        };

        private static ComboBox Combo(int w, string[] items, int sel)
        {
            var c = new ComboBox { Width = w, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 5, 3, 4) };
            c.Items.AddRange(items);
            c.SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, sel));
            return c;
        }

        /// <summary>把「任务栏媒体控件」总开关回填到两处勾选框（小组件页 / DLC 页），不触发事件。</summary>
        private void SyncWidgetCheckboxes()
        {
            _widgetUiSync = true;
            try
            {
                if (_wEnabled != null && !_wEnabled.IsDisposed) _wEnabled.Checked = _settings.TaskbarWidget;
                if (_chkTaskbar != null && !_chkTaskbar.IsDisposed) _chkTaskbar.Checked = _settings.TaskbarWidget;
                // 来源单选：建页时配置还没载入（_settings 是默认值），这里按配置文件回填
                if (_rbInner != null && !_rbInner.IsDisposed) _rbInner.Checked = _settings.TbSource == 0;
                if (_rbWpf != null && !_rbWpf.IsDisposed) _rbWpf.Checked = _settings.TbSource == 2;
                if (_rbOuter != null && !_rbOuter.IsDisposed) _rbOuter.Checked = _settings.TbSource == 1;
            }
            finally { _widgetUiSync = false; }
        }

        /// <summary>把这一页的设置写进配置并应用到控件。</summary>
        private void SaveWidgetSettings()
        {
            try
            {
                _settings.TbWidth = _wCustomWidth.Checked ? (int)_wWidth.Value : 420;
                _settings.TbWaveWidth = (int)_wWaveW.Value;
                _settings.TbControls = _wControls.Checked;
                _settings.TbControlsRight = _wCtrlSide.SelectedIndex == 1;
                _settings.TbVisualizer = _wWave.Checked;
                _settings.TbScrolling = _wScroll.Checked;
                _settings.TbHideWhenIdle = _wHideIdle.Checked;
                _settings.TbPauseOverlay = _wPauseOverlay.Checked;
                _settings.TbBlur = _wBg != null && _wBg.Checked;
                _settings.TbPos = _wPos.SelectedIndex;
                _settings.TbOnTaskbar = _wOnTaskbar != null && _wOnTaskbar.Checked;
                _settings.TbSource = _rbOuter != null && _rbOuter.Checked ? 1 : (_rbWpf != null && _rbWpf.Checked ? 2 : 0);
                Config.Save(_configPath, _items, _settings);
                ApplyTaskbarWidgetOptions();
                RefreshWidgetPreview();
            }
            catch (Exception ex) { Log.Write("保存小组件设置失败: " + ex.Message); }
        }

        /// <summary>切换小组件来源：内置 / 外部，并处理"两边同时显示"的冲突。</summary>
        private void SwitchWidgetSource(int src)
        {
            _settings.TbSource = src == 2 ? 2 : (src == 1 ? 1 : 0);
            try
            {
                if (_settings.TbSource == 2)
                {
                    // WPF 内嵌模式：收起自绘的那条，但保留它的轮询（媒体数据来源）
                    // 如果外部 FluentFlyout.exe 在跑，先结束它——否则两条小部件会叠在同一位置
                    if (CountFluentFlyout() > 0) KillFluentFlyout(true);
                    WpfWidgetHostForm.FeedEnabled = _settings.TaskbarWidget;
                    if (_settings.TaskbarWidget) { ToggleTaskbarWidget(false); ToggleTaskbarWidget(true); }
                }
                else if (_settings.TbSource == 1)
                {
                    // 外部模式：先收掉内置的（自绘 + WPF 都收），避免叠两条
                    WpfWidgetHostForm.FeedEnabled = false;
                    var wfOld = WpfWidgetHostForm.Active;
                    if (wfOld != null && !wfOld.IsDisposed) { try { wfOld.Hide(); } catch { } }
                    if (_tbWidget != null && !_tbWidget.IsDisposed) { _tbWidget.StopPolling(); _tbWidget.Hide(); }
                    EnsureSingleFluent();
                }
                else
                {
                    // 内置模式：如果外部在跑，问一句要不要结束（否则两条叠在任务栏上）
                    int n = CountFluentFlyout();
                    if (n > 0 && MessageBox.Show(this,
                            "检测到外部 FluentFlyout 正在运行（" + n + " 个实例）。\r\n\r\n"
                            + "两个小组件会叠在任务栏同一位置。要现在结束外部实例、只用内置吗？",
                            "防双开", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        KillFluentFlyout(false);
                }
                SaveWidgetSettings();
                if (_settings.TaskbarWidget) { ToggleTaskbarWidget(false); ToggleTaskbarWidget(true); }
                RefreshSourceState();
            }
            catch (Exception ex) { Log.Write("切换小组件来源失败: " + ex.Message); }
        }

        private static int CountFluentFlyout()
        {
            int n = 0;
            try
            {
                foreach (var p in Process.GetProcessesByName("FluentFlyout"))
                {
                    try { if (!p.HasExited) n++; } catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return n;
        }

        private void KillFluentFlyout(bool notify)
        {
            int killed = 0;
            try
            {
                foreach (var p in Process.GetProcessesByName("FluentFlyout"))
                {
                    try
                    {
                        if (p.HasExited) continue;      // 已退出的僵尸进程不算实例（句柄没释放会一直留在进程表里）
                        p.Kill();
                        killed++;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            Log.Write("防双开: 结束 FluentFlyout 实例 " + killed + " 个");
            if (notify) Report(killed > 0 ? ("已结束 " + killed + " 个 FluentFlyout 实例") : "没有在运行的 FluentFlyout", false);
            RefreshSourceState();
        }

        /// <summary>重启外部 FluentFlyout：先结束活着的实例，等它退干净再重新拉一份。
        /// 外部 FluentFlyout 偶尔会卡在“音频设备监控初始化失败”的状态（滚轮不调音、点不出 UI），重启即可恢复。</summary>
        private void RestartFluentFlyout()
        {
            try
            {
                KillFluentFlyout(false);
                for (int i = 0; i < 20 && CountFluentFlyout() > 0; i++) Thread.Sleep(100);
                bool ok = EnsureSingleFluent();
                if (ok) { Log.Write("外部 FluentFlyout 已重启"); Report("外部 FluentFlyout 已重启", false); }
            }
            catch (Exception ex) { Log.Write("重启 FluentFlyout 失败: " + ex.Message); Report("重启 FluentFlyout 失败: " + ex.Message, true); }
            RefreshSourceState();
        }

        /// <summary>确保外部 FluentFlyout 只有一份：已在跑就直接复用，不在跑才启动一次。</summary>
        private bool EnsureSingleFluent()
        {
            int before = CountFluentFlyout();
            if (before >= 1)
            {
                Log.Write("防双开: FluentFlyout 已在运行（" + before + " 个），不重复启动");
                return true;
            }
            string exe = FindFluentExe();
            if (string.IsNullOrEmpty(exe))
            {
                Report("没找到 FluentFlyout.exe，请先设置外部程序路径", true);
                return false;
            }
            try
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                Thread.Sleep(1200);
                int after = CountFluentFlyout();
                Log.Write("防双开: 启动 FluentFlyout → 现在 " + after + " 个实例");
                return after == 1;
            }
            catch (Exception ex)
            {
                Log.Write("启动 FluentFlyout 失败: " + ex.Message);
                Report("启动 FluentFlyout 失败: " + ex.Message, true);
                return false;
            }
        }

        private void RefreshSourceState()
        {
            if (_lblSrcState == null) return;
            int n = CountFluentFlyout();
            string srcText = _settings.TbSource == 2 ? "内置 FluentFlyout（WPF 嵌入）"
                           : _settings.TbSource == 1 ? "外部 FluentFlyout.exe"
                           : "自绘（旧版）";
            _lblSrcState.Text = srcText
                              + " ｜ 外部实例 " + n + " 个"
                              + (n > 1 ? "（⚠ 多开，请点「结束外部实例」）" : "");
            _lblSrcState.ForeColor = n > 1 ? Color.Firebrick : Color.DimGray;
        }

        /// <summary>画 28x28 的小图标：内置=显示器+播放三角，外部=窗口+音符。</summary>
        private static Image MakeWidgetIcon(bool inner)
        {
            var bmp = new Bitmap(28, 28);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(Color.FromArgb(96, 96, 108), 1.6f))
                using (var fill = new SolidBrush(Color.FromArgb(238, 239, 243)))
                using (var dark = new SolidBrush(Color.FromArgb(64, 64, 76)))
                {
                    if (inner)
                    {
                        var r = new Rectangle(2, 4, 24, 15);
                        g.FillRectangle(fill, r);
                        g.DrawRectangle(pen, r);
                        g.DrawLine(pen, 14, 19, 14, 23);
                        g.DrawLine(pen, 9, 23, 19, 23);
                        g.FillPolygon(dark, new[] { new PointF(11, 8), new PointF(11, 15), new PointF(17, 11.5f) });
                    }
                    else
                    {
                        var r = new Rectangle(2, 3, 24, 22);
                        g.FillRectangle(fill, r);
                        g.DrawRectangle(pen, r);
                        g.DrawLine(pen, 2, 9, 26, 9);
                        g.FillEllipse(dark, 7, 14, 4, 4);
                        g.DrawLine(pen, 9, 17, 9, 21);
                        g.DrawLine(pen, 9, 14, 13, 13);
                        g.FillEllipse(dark, 17, 12, 4, 4);
                        g.DrawLine(pen, 19, 14, 19, 20);
                    }
                }
            }
            return bmp;
        }

        private void RefreshWidgetPreview()
        {
            if (_wPreview == null) return;
            string pos = _wPos.SelectedIndex == 0 ? "贴左边" : (_wPos.SelectedIndex == 1 ? "居中" : "贴右边");
            RefreshSourceState();
            _wPreview.Text = pos + "   " + (_wCustomWidth.Checked ? _wWidth.Value + "px" : "自动 420px") +
                             "   波浪 " + _wWaveW.Value + "px" + (_wControls.Checked ? "   控制键" : "");
        }
    }
}
