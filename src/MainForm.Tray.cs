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
        private TabPage BuildTrayTab()
        {
            var page = new TabPage("托盘") { Padding = new Padding(3) };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(8, 8, 8, 6)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));

            var top = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
            var b1 = new Button { Text = "刷新列表", Size = new Size(100, 30), Margin = new Padding(2, 0, 6, 0) };
            b1.Click += (s, e) => LoadTrayIcons();
            var b2 = AppleTheme.MarkPrimary(new Button { Text = "应用勾选", Size = new Size(100, 30), Margin = new Padding(2, 0, 6, 0) });
            b2.Click += (s, e) => ApplyTrayIcons();
            var b3 = new Button { Text = "全部显示", Size = new Size(90, 30), Margin = new Padding(2, 0, 6, 0) };
            b3.Click += (s, e) => SetAllTray(true);
            var b4 = new Button { Text = "全部隐藏", Size = new Size(90, 30), Margin = new Padding(2, 0, 6, 0) };
            b4.Click += (s, e) => SetAllTray(false);
            var b5 = new Button { Text = "重启资源管理器生效", Size = new Size(150, 30), Margin = new Padding(12, 0, 2, 0) };
            b5.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "重启资源管理器会让任务栏闪一下（不影响正在运行的程序），继续？",
                                    "确认", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                Report("正在重启资源管理器…", false);
                Task.Run(() =>
                {
                    TrayIcons.RestartExplorer();
                    System.Threading.Thread.Sleep(1500);
                    Ui(() => { LoadTrayIcons(); Report("资源管理器已重启，改动生效", false); });
                });
            };
            top.Controls.Add(b1); top.Controls.Add(b2); top.Controls.Add(b3); top.Controls.Add(b4); top.Controls.Add(b5);
            layout.Controls.Add(top, 0, 0);

            _trayList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false
            };
            _trayList.Columns.Add("程序", 190);
            _trayList.Columns.Add("状态", 90);
            _trayList.Columns.Add("发行者", 150);
            _trayList.Columns.Add("路径", 480);
            _trayList.ItemChecked += (s, e) =>
            {
                if (_trayUpdating || e.Item == null) return;
                var g = e.Item.Tag as TrayIconEntry;
                if (g == null) return;
                g.Promoted = e.Item.Checked;        // 只改内存，点"应用勾选"才写注册表
            };
            layout.Controls.Add(_trayList, 0, 1);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 6, 0, 0) };
            var b6 = new Button { Text = "只隐藏勾选项", Size = new Size(120, 30), Margin = new Padding(2, 0, 6, 0) };
            b6.Click += (s, e) => HideCheckedTray();
            bottom.Controls.Add(b6);
            _trayHint = new Label
            {
                AutoSize = true,
                ForeColor = Color.Gray,
                Margin = new Padding(10, 8, 0, 0),
                Text = "勾上 = 常驻显示在任务栏；不勾 = 收进「隐藏的图标」里。改完点【应用勾选】，一般立刻生效；个别图标不听话再点【重启资源管理器生效】。"
            };
            bottom.Controls.Add(_trayHint);
            layout.Controls.Add(bottom, 0, 2);

            var tip = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.Gray,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "数据来自 Windows 11 的托盘登记表（HKCU\\Control Panel\\NotifyIconSettings），只影响「显示/隐藏」，不会卸载或关闭任何软件。"
            };
            layout.Controls.Add(tip, 0, 3);

            page.Controls.Add(layout);
            return page;
        }

        private bool _trayLoading;

        private void LoadTrayIcons()
        {
            if (_trayLoading) return;
            _trayLoading = true;
            if (_trayHint != null) _trayHint.Text = "正在读取托盘图标…";
            Task.Run(() =>
            {
                List<TrayIconEntry> icons = null;
                string err = null;
                var swBg = Stopwatch.StartNew();
                try { icons = TrayIcons.Load(); }
                catch (Exception ex) { err = ex.Message; }
                long bgMs = swBg.ElapsedMilliseconds;
                Ui(() =>
                {
                    var swUi = Stopwatch.StartNew();
                    _trayLoading = false;
                    try
                    {
                        if (err != null) { Report("读取托盘图标失败: " + err, true); return; }
                        _trayIcons = icons ?? new List<TrayIconEntry>();
                        _trayUpdating = true;
                        _trayList.BeginUpdate();
                        _trayList.Items.Clear();
                        var rows = new List<ListViewItem>(_trayIcons.Count);
                        foreach (var g in _trayIcons)
                        {
                            var lvi = new ListViewItem(g.Name) { Tag = g, Checked = g.Promoted };
                            lvi.SubItems.Add(g.Promoted ? "显示" : "隐藏");
                            lvi.SubItems.Add(g.Publisher ?? "");
                            lvi.SubItems.Add(g.Exe);
                            if (!g.Promoted) lvi.ForeColor = Color.DimGray;
                            rows.Add(lvi);
                        }
                        _trayList.Items.AddRange(rows.ToArray());
                        _trayList.EndUpdate();
                        _trayUpdating = false;
                        if (_trayHint != null)
                            _trayHint.Text = "共 " + _trayIcons.Count + " 个后台图标（勾上=常驻显示，不勾=收进溢出区）；改完点【应用勾选】，立即生效";
                        Log.Write("托盘: 读到 " + _trayIcons.Count + " 个后台图标（后台 " + bgMs + "ms / UI 填充 " + swUi.ElapsedMilliseconds + "ms）");
                    }
                    catch (Exception ex)
                    {
                        _trayUpdating = false;
                        Report("读取托盘图标失败: " + ex.Message, true);
                    }
                });
            });
        }

        private void ApplyTrayIcons()
        {
            int changed = 0;
            try
            {
                foreach (var g in _trayIcons)
                    if (TrayIcons.SetVisible(g.Exe, g.Promoted)) changed++;
                Report("已写入 " + changed + " 项，任务栏会立刻刷新", false, 2200);
                Log.Write("托盘: 应用了 " + changed + " 项");
            }
            catch (Exception ex) { Report("应用失败: " + ex.Message, true); }
        }

        private void SetAllTray(bool visible)
        {
            _trayUpdating = true;
            foreach (ListViewItem it in _trayList.Items) it.Checked = visible;
            _trayUpdating = false;
            foreach (var g in _trayIcons) g.Promoted = visible;
            ApplyTrayIcons();
        }

        private void HideCheckedTray()
        {
            int n = 0;
            foreach (ListViewItem it in _trayList.Items)
            {
                if (!it.Checked) continue;
                var g = it.Tag as TrayIconEntry;
                if (g == null) continue;
                g.Promoted = false;
                TrayIcons.SetVisible(g.Exe, false);
                it.Checked = false;
                it.SubItems[1].Text = "隐藏";
                it.ForeColor = Color.DimGray;
                n++;
            }
            Report(n > 0 ? ("已隐藏 " + n + " 项") : "没有勾选项", n == 0);
        }
        private void SetupTray()
        {
            _tray = new NotifyIcon
            {
                Icon = Icon,
                Text = "AudioMon3tr 音频管家",
                Visible = true
            };
            // 让 Windows 11 把本程序图标记为「常驻显示」：写 HKCU\Control Panel\NotifyIconSettings 的 IsPromoted=1。
            // 注意：资源管理器只在重建托盘时读取这个标记，所以刚改完当前可能还看不到——托盘菜单里有「修复托盘图标显示」。
            try
            {
                string self = Application.ExecutablePath;
                bool ok = TrayIcons.SetVisible(self, true);
                Log.Write("托盘图标: " + (ok ? "已标记为常驻显示" : "托盘登记表里暂无本程序条目（资源管理器重建托盘后会自动登记）"));
            }
            catch (Exception ex) { Log.Write("托盘图标: 标记常驻显示失败: " + ex.Message); }

            var menu = new ContextMenuStrip();
            menu.Items.Add("显示主窗口", null, (s, e) => ShowMain());
            menu.Items.Add("托盘图标没显示？点这里修复（重启资源管理器）", null, (s, e) =>
            {
                if (MessageBox.Show(this,
                        "会重启一次 Windows 资源管理器（任务栏闪一下，已打开的软件不受影响），确定吗？",
                        "AudioMon3tr", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Task.Run(() =>
                {
                    try { TrayIcons.SetVisible(Application.ExecutablePath, true); } catch { }
                    bool ok = TrayIcons.RestartExplorer();
                    Log.Write("托盘菜单: 重启资源管理器复位托盘图标 → " + ok);
                    Ui(() => Report(ok ? "资源管理器已重启，本程序图标现在应该常驻在右下角了" : "重启资源管理器失败", !ok));
                });
            });
            // 外观：跟随系统 / 浅色 / 深色（立即生效并写回配置 @uiTheme）
            var appearance = new ToolStripMenuItem("外观");
            Action<string, string> addTheme = null;
            addTheme = (mode, label) =>
            {
                var item = new ToolStripMenuItem(label) { CheckOnClick = false };
                item.Click += (s, e) =>
                {
                    try
                    {
                        _settings.UiTheme = mode;
                        Config.Save(_configPath, _items, _settings);
                        ApplyAppearance();
                        Log.Write("外观: 已切换为 " + mode);
                        Report("外观已切换：" + label, false);
                    }
                    catch (Exception ex) { Report("切换外观失败: " + ex.Message, true); }
                };
                appearance.DropDownItems.Add(item);
            };
            addTheme("system", "跟随系统");
            addTheme("light", "浅色");
            addTheme("dark", "深色");
            appearance.DropDownOpening += (s, e) =>
            {
                string cur = AppleTheme.Normalize(_settings.UiTheme);
                foreach (ToolStripItem it in appearance.DropDownItems)
                {
                    var mi = it as ToolStripMenuItem;
                    if (mi == null) continue;
                    mi.Checked = (cur == "system" && mi.Text == "跟随系统")
                              || (cur == "light" && mi.Text == "浅色")
                              || (cur == "dark" && mi.Text == "深色");
                }
            };
            menu.Items.Add(appearance);
            // 开机自启开关：直接勾选就生效（写/删 HKCU Run 项，与设置页的「开机自动启动」是同一个开关）
            var startupItem = new ToolStripMenuItem("开机自启动（随 Windows 启动）")
            {
                Checked = IsStartupEnabled(),
                CheckOnClick = true
            };
            startupItem.Click += (s, e) =>
            {
                try
                {
                    SetStartup(startupItem.Checked);
                    if (_chkStartup != null) _chkStartup.Checked = startupItem.Checked;
                    Log.Write("托盘菜单: 开机自启 " + (startupItem.Checked ? "开" : "关"));
                    Report(startupItem.Checked ? "已开启开机自启动" : "已关闭开机自启动", false);
                }
                catch (Exception ex)
                {
                    startupItem.Checked = IsStartupEnabled();
                    Report("设置开机自启失败: " + ex.Message, true);
                }
            };
            menu.Items.Add(startupItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("FxSound 开 / 关", null, (s, e) => DoFxToggle());
            menu.Items.Add("把 FxSound 窗口收进托盘", null, (s, e) => HideFxWindowNow());
            menu.Items.Add("统一三个角色的默认输出", null, (s, e) =>
            {
                Task.Run(() =>
                {
                    string r = AudioEndpoints.UnifyRoles();
                    Log.Write("托盘菜单: " + r);
                    Ui(() => Report(r, r.IndexOf("失败") >= 0));
                });
            });
            // Equalizer APO 自检 / 一键修复（USB 端点 GUID 变了以后 APO 会"脱挂"）
            menu.Items.Add("检查 Equalizer APO 挂载", null, (s, e) =>
            {
                string msg = EapoCheck.Run();
                Report(msg ?? "Equalizer APO 已正确挂载到当前输出设备", msg != null, 5000);
            });
            menu.Items.Add("修复 Equalizer APO 挂载（重跑安装器）", null, async (s, e) =>
            {
                string r = await Task.Run(() => EapoCheck.Fix());
                Log.Write("托盘菜单: " + r);
                Report(r, r.IndexOf("失败", StringComparison.Ordinal) >= 0, 6000);
            });
            menu.Items.Add(new ToolStripSeparator());

            // 花再 Halo PixelBar 屏：现在由本程序原生 HID 直连下发时间 + 天气（不再重启 TempoHub）
            menu.Items.Add("同步花再音响屏（校时 + 天气）", null, async (s, e) =>
            {
                string r = await Task.Run(() => PixelBarSync.SyncNow(_settings, true, true));
                Log.Write("托盘菜单: 花再音响同步 → " + r);
                Report(r, r.IndexOf("失败", StringComparison.Ordinal) >= 0 || r.IndexOf("未找到", StringComparison.Ordinal) >= 0, 8000);
            });
            menu.Items.Add(new ToolStripSeparator());
            // OBS 录制控制（和 Alt+F9 是同一套逻辑，热键被占用时也能用）
            menu.Items.Add("OBS 录制（开始 / 停止保存）", null, (s2, e2) => Task.Run(() => ObsToggleRecord()));
            menu.Items.Add("OBS 停止录制", null, (s2, e2) => Task.Run(() => ObsStopRecord()));
            menu.Items.Add("打开 OBS 录制目录", null, (s2, e2) => Task.Run(() => ObsOpenRecordFolder()));
            var obsAuto = new ToolStripMenuItem("OBS 开机自启")
            {
                Checked = _settings.ObsAutoStart,
                CheckOnClick = true
            };
            obsAuto.Click += (s2, e2) => { ApplyObsAutoStart(obsAuto.Checked, true); };
            menu.Items.Add(obsAuto);
            menu.Items.Add("OBS 点 X 时收进托盘（不退出）", null, (s2, e2) => EnsureObsTrayOnClose(true));
            var obsKeep = new ToolStripMenuItem("OBS 常驻后台（关掉自动拉起）")
            {
                Checked = _settings.ObsKeepAlive,
                CheckOnClick = true
            };
            obsKeep.Click += (s2, e2) =>
            {
                _settings.ObsKeepAlive = obsKeep.Checked;
                try { Config.Save(_configPath, _items, _settings); } catch { }
                Log.Write("OBS 常驻后台: " + (obsKeep.Checked ? "开" : "关"));
                Report(obsKeep.Checked ? "已开启 OBS 常驻后台" : "已关闭 OBS 常驻后台（可以用 OBS 的 X 正常退出）", false);
            };
            menu.Items.Add(obsKeep);
            menu.Items.Add(new ToolStripSeparator());
            // 声音发颤 / 卡住时的一键自救：结束并干净重启 FxSound，然后把之前的状态重新套用回去
            menu.Items.Add("重启 FxSound（声音发颤/卡住时用）", null, (s, e) => RestartFxAndReapply());
            menu.Items.Add("重启 Windows 音频服务（需管理员）", null, (s, e) => RestartAudioService());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, (s, e) => Quit());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => ShowMain();
        }

        private void HideFxWindowNow()
        {
            string exe = _settings.FxExe;
            Task.Run(() =>
            {
                bool did = FxSound.HideMainWindow(exe);
                Ui(() => Report(did ? "已把 FxSound 的窗口收回托盘" : "FxSound 窗口本来就没露在外面", false));
            });
        }

        private void ShowMain()
        {
            ShowInTaskbar = _settings.TaskbarIcon;
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        private void HideToTray()
        {
            Hide();
            ShowInTaskbar = false;
            // 兜底：WinForms 偶尔在窗口初次隐藏时会丢掉图标注册，这里强制把 NotifyIcon 保持可见。
            if (_tray != null) _tray.Visible = true;
            if (_tray != null && _settings.ShowToast)
                _tray.ShowBalloonTip(1200, "AudioMon3tr", "已最小化到托盘，热键继续有效。", ToolTipIcon.Info);
        }

        private void StartFxQuietSweep()
        {
            if (!Program.ForceTray) return;
            bool autoStart;
            try { autoStart = _settings.FxAutoStart || FxSound.IsAutoStartEnabled(); }
            catch { autoStart = _settings.FxAutoStart; }
            if (!autoStart) return;
            string exe = _settings.FxExe;
            Task.Run(() =>
            {
                // 头 2 分钟每 0.4 秒看一眼，只要它露头就收回去。
                // 主要防的是 Windows「登录后自动重新打开我的应用」在登录后一二十秒才把它拉起来；
                // 0.4 秒的粒度基本上看不到闪窗（窗口枚举很轻，不看进程也不起进程）。
                for (int i = 0; i < 300; i++)
                {
                    System.Threading.Thread.Sleep(400);
                    try { FxSound.HideMainWindowQuiet(exe); } catch { }
                }
            });
        }

        private void Quit()
        {
            try { if (_hotkeys != null) _hotkeys.Dispose(); } catch { }
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            Application.Exit();
        }

        /// <summary>
        /// 点「最小化」时直接收进托盘（和点 X 一样），不要留在任务栏上。
        /// 以前没有这个处理，最小化后窗口只是缩到任务栏，看起来像"窗口不见了但托盘也没有"。
        /// </summary>
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized && _tray != null)
            {
                HideToTray();
                // Hide 之后要把状态还原成 Normal，否则下次 ShowMain() 会先回到"最小化"状态
                WindowState = FormWindowState.Normal;
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            SetupTray();
            StartFxQuietSweep();
            // 第一次运行（刚生成配置）就直接显示窗口，方便设置；之后才按“启动后最小化”来
            if (!_firstRun && (_settings.StartMinimized || Program.ForceTray))
                HideToTray();
            try { BeginInvoke(new Action(StartTabWarmUp)); } catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_legacyWarning != null)
            {
                string msg = _legacyWarning;
                _legacyWarning = null;
                BeginInvoke(new Action(() =>
                    MessageBox.Show(this, msg, "AudioMon3tr 提示", MessageBoxButtons.OK, MessageBoxIcon.Information)));
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            base.OnFormClosing(e);
        }
    }
}
