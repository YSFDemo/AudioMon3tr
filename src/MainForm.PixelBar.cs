using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// 「花再音响」页：把 Halo PixelBar 屏上的时间和天气，改成由本程序原生 HID 直连下发。
    ///
    /// 线程契约（用户铁律）：
    ///   · 本文件所有按钮回调只做「读控件 + Task.Run」，UI 线程绝不碰 USB/网络；
    ///   · 所有同步动作都跑在后台线程，结果通过 Ui(...) 回填界面。
    /// </summary>
    public partial class MainForm
    {
        // ---- 控件 ----
        private CheckBox _chkPixelSync;
        private CheckBox _chkPixelBoot;
        private CheckBox _chkPixelStartup;
        private CheckBox _chkPixel12h;
        private ComboBox _cboPixelTime;
        private ComboBox _cboPixelWeather;
        private ComboBox _cboPixelCity;
        private RadioButton _rbPixelIp;
        private RadioButton _rbPixelCity;
        private RadioButton _rbPixelCustom;
        private TextBox _txtPixelText;
        private TextBox _txtPixelStatus;
        private Timer _pixelStatusTimer;

        // 下拉框显示文本 → 实际分钟数
        private static readonly int[] PixelTimeChoices = { 0, 5, 10, 30, 60 };
        private static readonly string[] PixelTimeLabels = { "关闭（不同步）", "每 5 分钟", "每 10 分钟", "每 30 分钟", "每 60 分钟" };
        private static readonly int[] PixelWeatherChoices = { 0, 30, 60, 120, 240, 720, 1440 };
        private static readonly string[] PixelWeatherLabels = { "关闭（不同步）", "每 30 分钟", "每 1 小时", "每 2 小时", "每 4 小时", "每 12 小时", "每 24 小时" };

        private TabPage BuildPixelBarTab()
        {
            var page = new TabPage("花再音响") { Padding = new Padding(3), AutoScroll = true };

            int y = 14;
            page.Controls.Add(new Label
            {
                Text = "这台屏（EDIFIER TempoHub Halo PixelBar）的时间和天气，以前靠后台偷偷重启厂家软件下发；现在由本程序直接走 USB HID 下发，不依赖 TempoHub。",
                Location = new Point(20, y),
                AutoSize = true
            });
            y += 26;

            // ---------------- 开关 ----------------
            var gbOn = new AppleGroupBox { Text = "同步开关", Location = new Point(16, y), Size = new Size(880, 116) };
            _chkPixelSync = new CheckBox
            {
                Text = "启用花再音响屏同步（时间 + 天气）",
                Location = new Point(20, 24),
                AutoSize = true
            };
            _chkPixelSync.CheckedChanged += (s, e) => UpdatePixelEnabledState();
            gbOn.Controls.Add(_chkPixelSync);

            _chkPixelBoot = new CheckBox
            {
                Text = "程序启动后先同步一次（开机时等 8 秒，避开 USB 还没就绪）",
                Location = new Point(20, 52),
                AutoSize = true
            };
            gbOn.Controls.Add(_chkPixelBoot);

            _chkPixelStartup = new CheckBox
            {
                Text = "开机自动启动 AudioMon3tr（随 Windows 启动到托盘）",
                Location = new Point(20, 80),
                AutoSize = true
            };
            gbOn.Controls.Add(_chkPixelStartup);
            page.Controls.Add(gbOn);
            y += 130;

            // ---------------- 频率 ----------------
            var gbFreq = new AppleGroupBox { Text = "同步频率", Location = new Point(16, y), Size = new Size(880, 92) };
            gbFreq.Controls.Add(new Label { Text = "校时间隔", Location = new Point(20, 30), AutoSize = true });
            _cboPixelTime = new ComboBox
            {
                Location = new Point(96, 26),
                Width = 170,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cboPixelTime.Items.AddRange(PixelTimeLabels);
            gbFreq.Controls.Add(_cboPixelTime);

            gbFreq.Controls.Add(new Label { Text = "天气间隔", Location = new Point(300, 30), AutoSize = true });
            _cboPixelWeather = new ComboBox
            {
                Location = new Point(382, 26),
                Width = 170,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cboPixelWeather.Items.AddRange(PixelWeatherLabels);
            gbFreq.Controls.Add(_cboPixelWeather);

            _chkPixel12h = new CheckBox
            {
                Text = "屏上用 12 小时制（关 = 24 小时制）",
                Location = new Point(590, 28),
                AutoSize = true
            };
            gbFreq.Controls.Add(_chkPixel12h);
            page.Controls.Add(gbFreq);
            y += 106;

            // ---------------- 天气定位 ----------------
            var gbLoc = new AppleGroupBox { Text = "天气定位（自动取实时天气，推到屏上的天气通道）", Location = new Point(16, y), Size = new Size(880, 168) };
            _rbPixelIp = new RadioButton
            {
                Text = "自动（按 IP 定位；失败时回退到下面选的城市）",
                Location = new Point(20, 26),
                AutoSize = true
            };
            _rbPixelIp.CheckedChanged += (s, e) => UpdatePixelEnabledState();
            gbLoc.Controls.Add(_rbPixelIp);

            _rbPixelCity = new RadioButton
            {
                Text = "指定城市：",
                Location = new Point(20, 56),
                AutoSize = true
            };
            _rbPixelCity.CheckedChanged += (s, e) => UpdatePixelEnabledState();
            gbLoc.Controls.Add(_rbPixelCity);

            _cboPixelCity = new ComboBox
            {
                Location = new Point(104, 52),
                Width = 240,
                DropDownStyle = ComboBoxStyle.DropDown   // 可下拉选，也可手打
            };
            gbLoc.Controls.Add(_cboPixelCity);

            _rbPixelCustom = new RadioButton
            {
                Text = "自己写：",
                Location = new Point(20, 88),
                AutoSize = true
            };
            _rbPixelCustom.CheckedChanged += (s, e) => UpdatePixelEnabledState();
            gbLoc.Controls.Add(_rbPixelCustom);

            _txtPixelText = new TextBox
            {
                Location = new Point(104, 84),
                Width = 560
            };
            gbLoc.Controls.Add(_txtPixelText);

            gbLoc.Controls.Add(new Label
            {
                Text = "提示：屏上文本按设备上限自动截断（约 80 字）。选「自己写」时不联网，直接把这段文字推上去。",
                Location = new Point(20, 122),
                AutoSize = true,
                ForeColor = Color.FromArgb(90, 90, 90)
            });
            page.Controls.Add(gbLoc);
            y += 182;

            // ---------------- 按钮 ----------------
            var btnProbe = new Button { Text = "测试连接", Location = new Point(16, y), Size = new Size(110, 34) };
            btnProbe.Click += (s, e) => RunPixelTask("测试连接", () => PixelBarSync.Probe());
            page.Controls.Add(btnProbe);

            var btnTime = new Button { Text = "立即校时", Location = new Point(136, y), Size = new Size(110, 34) };
            btnTime.Click += (s, e) => RunPixelTask("立即校时", () => PixelBarSync.SyncNow(_settings, true, false));
            page.Controls.Add(btnTime);

            var btnWx = new Button { Text = "立即推天气", Location = new Point(256, y), Size = new Size(110, 34) };
            btnWx.Click += (s, e) => RunPixelTask("立即推天气", () => PixelBarSync.SyncNow(_settings, false, true));
            page.Controls.Add(btnWx);

            var btnSave = AppleTheme.MarkPrimary(new Button { Text = "保存并生效", Location = new Point(376, y), Size = new Size(130, 34) });
            btnSave.Click += (s, e) => SavePixelBarPage();
            page.Controls.Add(btnSave);

            var btnRefresh = new Button { Text = "刷新状态", Location = new Point(516, y), Size = new Size(110, 34) };
            btnRefresh.Click += (s, e) => RefreshPixelStatus();
            page.Controls.Add(btnRefresh);
            y += 46;

            // ---------------- 状态 ----------------
            var gbStatus = new AppleGroupBox { Text = "最近一次同步", Location = new Point(16, y), Size = new Size(880, 150) };
            _txtPixelStatus = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(20, 24),
                Size = new Size(830, 114),
                BackColor = AppleTheme.Surface,
                ForeColor = AppleTheme.Text,
                BorderStyle = BorderStyle.None
            };
            gbStatus.Controls.Add(_txtPixelStatus);
            page.Controls.Add(gbStatus);

            // 城市下拉内容（一次性生成，不联网）
            try
            {
                foreach (string c in PixelBarWeather.CityNames()) _cboPixelCity.Items.Add(c);
            }
            catch { }

            // 状态自动刷新：后台同步（含启动后 8 秒那次）完成后，页面不用手动点「刷新状态」也能看到结果。
            // 只读一个静态字符串，UI 线程零 IO。
            _pixelStatusTimer = new Timer { Interval = 2000 };
            _pixelStatusTimer.Tick += (s, e) =>
            {
                if (IsDisposed || Disposing) { try { _pixelStatusTimer.Stop(); } catch { } return; }
                if (_tabs != null && _tabs.SelectedTab == page) RefreshPixelStatus();
            };
            _pixelStatusTimer.Start();

            LoadPixelBarFromSettings();
            UpdatePixelEnabledState();
            return page;
        }

        // ------------------------------------------------------------ 控件 ↔ 配置
        /// <summary>把配置回填到本页控件（启动/重载配置时调用）。</summary>
        private void LoadPixelBarFromSettings()
        {
            if (_chkPixelSync == null) return;
            AppSettings st = _settings;

            _chkPixelSync.Checked = st.PixelSync;
            _chkPixelBoot.Checked = st.PixelAutoStartSync;
            _chkPixel12h.Checked = st.Pixel12h != 0;
            try { _chkPixelStartup.Checked = IsStartupEnabled(); } catch { }

            _cboPixelTime.SelectedIndex = Math.Max(0, Array.IndexOf(PixelTimeChoices, st.PixelTimeMin));
            _cboPixelWeather.SelectedIndex = Math.Max(0, Array.IndexOf(PixelWeatherChoices, st.PixelWeatherMin));

            string mode = Config.NormalizeLocMode(st.PixelLocMode);
            _rbPixelIp.Checked = mode == "ip";
            _rbPixelCustom.Checked = mode == "custom";
            _rbPixelCity.Checked = mode == "city";

            string city = string.IsNullOrEmpty(st.PixelCity) ? "北京" : st.PixelCity;
            try
            {
                if (!_cboPixelCity.Items.Contains(city)) _cboPixelCity.Items.Add(city);
                _cboPixelCity.Text = city;
            }
            catch { }

            _txtPixelText.Text = st.PixelText ?? "";
            RefreshPixelStatus();
        }

        /// <summary>把本页控件写回配置对象（不落盘；由 SaveAndApply / 本页按钮统一保存）。</summary>
        private void SavePixelBarToSettings()
        {
            if (_chkPixelSync == null) return;
            AppSettings st = _settings;

            st.PixelSync = _chkPixelSync.Checked;
            st.PixelAutoStartSync = _chkPixelBoot.Checked;
            st.Pixel12h = _chkPixel12h.Checked ? 1 : 0;
            st.PixelTimeMin = PixelTimeChoices[Math.Max(0, _cboPixelTime.SelectedIndex)];
            st.PixelWeatherMin = PixelWeatherChoices[Math.Max(0, _cboPixelWeather.SelectedIndex)];
            st.PixelLocMode = _rbPixelIp.Checked ? "ip" : (_rbPixelCustom.Checked ? "custom" : "city");
            st.PixelCity = (_cboPixelCity.Text ?? "").Trim();
            if (st.PixelCity.Length == 0) st.PixelCity = "北京";
            st.PixelText = (_txtPixelText.Text ?? "").Trim();

            // 开机自启：与「设置」页的那个勾选是同一个注册表项，保持一致
            if (_chkPixelStartup.Checked != IsStartupEnabled())
            {
                try { SetStartup(_chkPixelStartup.Checked); }
                catch (Exception ex) { Report("写入开机自启失败: " + ex.Message, true); }
            }
            if (_chkStartup != null) _chkStartup.Checked = IsStartupEnabled();
        }

        /// <summary>本页「保存并生效」：落盘 + 重新排班 + 立刻反馈。</summary>
        private void SavePixelBarPage()
        {
            SavePixelBarToSettings();
            try { Config.Save(_configPath, _items, _settings); }
            catch (Exception ex) { Report("保存配置失败: " + ex.Message, true); return; }

            PixelBarSync.Start(_settings);
            Log.Write("花再音响: 设置已保存（同步=" + (_settings.PixelSync ? "开" : "关") +
                      "，校时=" + _settings.PixelTimeMin + " 分钟 / 天气=" + _settings.PixelWeatherMin +
                      " 分钟，定位=" + _settings.PixelLocMode + "）");
            RefreshPixelStatus();
            Report("花再音响设置已保存", false);
        }

        /// <summary>按「总开关 / 定位方式」联动禁用控件。</summary>
        private void UpdatePixelEnabledState()
        {
            if (_cboPixelTime == null) return;
            bool on = _chkPixelSync.Checked;
            _chkPixelBoot.Enabled = on;
            _chkPixel12h.Enabled = on;
            _cboPixelTime.Enabled = on;
            _cboPixelWeather.Enabled = on;
            _rbPixelIp.Enabled = on;
            _rbPixelCity.Enabled = on;
            _rbPixelCustom.Enabled = on;
            bool useCity = on && _rbPixelCity.Checked;
            bool useText = on && _rbPixelCustom.Checked;
            _cboPixelCity.Enabled = useCity;
            _txtPixelText.Enabled = useText;
        }

        // ------------------------------------------------------------ 后台动作
        /// <summary>
        /// 统一的后台执行器：UI 线程只起任务，结果回填状态框。
        /// 同步动作可能耗时数秒（USB + 联网取天气），绝不在这里阻塞消息循环。
        /// </summary>
        private void RunPixelTask(string title, Func<string> work)
        {
            SetPixelStatus(title + (PixelBarSync.Busy ? " …（上一次同步还没结束，稍后重试）" : " …（后台执行中）"));
            Task.Run(() =>
            {
                string result;
                try { result = work() ?? "(无返回)"; }
                catch (Exception ex)
                {
                    result = "✘ " + title + " 异常：" + ex.Message;
                    Log.Write("花再音响: " + title + " 异常 " + ex);
                }
                try
                {
                    Ui(() => SetPixelStatus(title + "：" + Environment.NewLine + result));
                }
                catch (Exception)
                {
                    // 窗口可能已经关了，忽略
                }
            });
        }

        private void RefreshPixelStatus()
        {
            SetPixelStatus(PixelBarSync.LastStatus ?? "(还没同步过)");
        }

        private void SetPixelStatus(string text)
        {
            if (_txtPixelStatus == null) return;
            if (_txtPixelStatus.IsDisposed) return;
            _txtPixelStatus.Text = text;
        }

        /// <summary>按页签标题切页（菜单项用，别再用会过时的索引）。</summary>
        private void SelectTabByText(string text)
        {
            if (_tabs == null) return;
            foreach (TabPage p in _tabs.TabPages)
            {
                if (string.Equals(p.Text, text, StringComparison.Ordinal))
                {
                    _tabs.SelectedTab = p;
                    return;
                }
            }
        }
    }
}
