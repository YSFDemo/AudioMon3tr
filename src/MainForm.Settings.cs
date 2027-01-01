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
        private ComboBox _cmbRunLevel;

        private TabPage BuildSettingsTab()
        {
            var page = new TabPage("设置") { Padding = new Padding(8), AutoScroll = true };

            int y = 8;
            // ---- 卡片 1：外部程序路径 ----
            var grpPaths = new AppleGroupBox { Text = "外部程序路径", Location = new Point(10, y), Size = new Size(900, 134) };
            grpPaths.Controls.Add(new Label { Text = "Wallpaper Engine (wallpaper64.exe)", Location = new Point(16, 30), AutoSize = true, Tag = "apple:secondary" });
            _txtWe = new TextBox { Location = new Point(16, 50), Width = 758 };
            grpPaths.Controls.Add(_txtWe);
            var btnWe = new Button { Text = "浏览…", Location = new Point(784, 48), Size = new Size(96, 30) };
            btnWe.Click += (s, e) =>
            {
                using (var d = new System.Windows.Forms.OpenFileDialog { Filter = "wallpaper64.exe|wallpaper64.exe|所有程序|*.exe" })
                    if (d.ShowDialog(this) == DialogResult.OK) _txtWe.Text = d.FileName;
            };
            grpPaths.Controls.Add(btnWe);

            grpPaths.Controls.Add(new Label { Text = "FxSound (FxSound.exe)", Location = new Point(16, 82), AutoSize = true, Tag = "apple:secondary" });
            _txtFx = new TextBox { Location = new Point(16, 102), Width = 758 };
            grpPaths.Controls.Add(_txtFx);
            var btnFx = new Button { Text = "浏览…", Location = new Point(784, 100), Size = new Size(96, 30) };
            btnFx.Click += (s, e) =>
            {
                using (var d = new System.Windows.Forms.OpenFileDialog { Filter = "FxSound.exe|FxSound.exe|所有程序|*.exe" })
                    if (d.ShowDialog(this) == DialogResult.OK) _txtFx.Text = d.FileName;
            };
            grpPaths.Controls.Add(btnFx);
            page.Controls.Add(grpPaths);
            y += 146;

            // ---- 卡片 2：开机自启动与权限 ----
            var grpBoot = new AppleGroupBox { Text = "开机自启动与运行权限", Location = new Point(10, y), Size = new Size(900, 128) };
            _chkStartup = new CheckBox { Text = "开机自动启动（登录后静默启动到托盘）", Location = new Point(16, 30), AutoSize = true };
            grpBoot.Controls.Add(_chkStartup);

            grpBoot.Controls.Add(new Label { Text = "自启的运行权限：", Location = new Point(36, 64), AutoSize = true, Tag = "apple:secondary" });
            _cmbRunLevel = new ComboBox { Location = new Point(164, 60), Width = 490, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbRunLevel.Items.Add("普通权限（不弹 UAC；切电源/写 Equalizer APO 会失败）");
            _cmbRunLevel.Items.Add("管理员最高权限（推荐：电源计划、Equalizer APO 都需要）");
            _cmbRunLevel.Items.Add("系统服务 SYSTEM（后台核心用：界面无法显示，暂未启用）");
            _cmbRunLevel.SelectedIndex = (_settings != null && AutoStart.NormalizeLevel(_settings.RunLevel) == AutoStart.RunLevelUser) ? 0 : 1;
            _cmbRunLevel.SelectedIndexChanged += (s2, e2) =>
            {
                if (_cmbRunLevel.SelectedIndex == 2)
                {
                    _cmbRunLevel.SelectedIndex = 1;
                    MessageBox.Show(this, "SYSTEM 会话（session 0）没有可见桌面，整个程序跑在 SYSTEM 下界面会看不见。\n\n"
                        + "管理员最高权限已经是「静默启动 + 不弹 UAC + 能调电源」的最佳档位。\n"
                        + "将来要做 SYSTEM 后台核心时，会走「后台服务 + 管理员界面 IPC」的双进程方案。", "权限档位说明");
                }
            };
            grpBoot.Controls.Add(_cmbRunLevel);

            _chkStartMin = new CheckBox { Text = "启动后最小化到托盘（不弹窗）", Location = new Point(16, 94), AutoSize = true };
            grpBoot.Controls.Add(_chkStartMin);
            page.Controls.Add(grpBoot);
            y += 140;

            // ---- 卡片 3：交互与音频守护 ----
            var grpBehavior = new AppleGroupBox { Text = "交互体验与音频守护", Location = new Point(10, y), Size = new Size(900, 214) };
            int by = 30;
            _chkClickRun = new CheckBox { Text = "点击列表行就立即执行（沿用旧脚本习惯）", Location = new Point(16, by), AutoSize = true };
            grpBehavior.Controls.Add(_chkClickRun); by += 30;
            _chkToast = new CheckBox { Text = "切换后在屏幕上显示浮层提示（Toast）", Location = new Point(16, by), AutoSize = true };
            grpBehavior.Controls.Add(_chkToast); by += 30;
            _chkTaskbarIcon = new CheckBox { Text = "在任务栏显示本程序图标（取消 = 只在托盘里，任务栏不占位置）", Location = new Point(16, by), AutoSize = true };
            grpBehavior.Controls.Add(_chkTaskbarIcon); by += 30;
            _chkMicRoles = new CheckBox { Text = "麦克风同时设为「默认设备 + 默认通信设备」（关掉则只设默认设备）", Location = new Point(16, by), AutoSize = true };
            grpBehavior.Controls.Add(_chkMicRoles); by += 30;
            _chkLockOutput = new CheckBox
            {
                Text = "锁定输出：别的程序（LegionZone / XIBERIA / Nahimic）把默认输出改走时，自动抢回上次切的设备",
                Location = new Point(16, by),
                AutoSize = true
            };
            grpBehavior.Controls.Add(_chkLockOutput); by += 30;
            _chkFxStartup = new CheckBox { Text = "让 FxSound 安静待在后台：随 Windows 启动 + 只留托盘 + 关掉它自己的提示弹窗", Location = new Point(16, by), AutoSize = true };
            grpBehavior.Controls.Add(_chkFxStartup);
            page.Controls.Add(grpBehavior);
            y += 228;

            // ---- 操作栏 ----
            var btnSave = AppleTheme.MarkPrimary(new Button { Text = "保存设置", Location = new Point(12, y), Size = new Size(116, 34) });
            btnSave.Click += (s, e) => SaveAndApply(true);
            page.Controls.Add(btnSave);

            var btnAuto = new Button { Text = "自动检测路径", Location = new Point(138, y), Size = new Size(126, 34) };
            btnAuto.Click += (s, e) => AutoDetectPaths();
            page.Controls.Add(btnAuto);

            var btnStart = new Button { Text = "打开程序文件夹", Location = new Point(274, y), Size = new Size(136, 34) };
            btnStart.Click += (s, e) => OpenFolder(AppDir);
            page.Controls.Add(btnStart);

            var btnUninst = AppleTheme.MarkDestructive(new Button { Text = "卸载本程序…", Location = new Point(786, y), Size = new Size(122, 34) });
            btnUninst.Click += (s, e) => DoUninstallUi();
            page.Controls.Add(btnUninst);

            return page;
        }

        private TabPage BuildHelpTab()
        {
            var page = new TabPage("说明") { Padding = new Padding(10) };
            var card = new AppleGroupBox { Text = "使用指南与环境信息", Dock = DockStyle.Fill, Padding = new Padding(14, 30, 14, 14) };
            var box = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = AppleTheme.Surface,
                ForeColor = AppleTheme.Text,
                Font = AppleTheme.Body,
                Text = HelpText()
            };
            card.Controls.Add(box);
            page.Controls.Add(card);
            return page;
        }

        private string HelpText()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("AudioMon3tr 音频管家 —— 输出切换 + 麦克风配对 + FxSound + 墙纸");
            sb.AppendLine();
            sb.AppendLine("【热键项】每一行 = 一个可以按热键执行的动作");
            sb.AppendLine("  ·音频输出：切系统默认播放设备；如果填了「关联麦克风」，会顺便把默认录音设备也切过去。");
            sb.AppendLine("     （例：切到「耳机扬声器」的同时把默认麦克风切成「麦克风 (XIBERIA S21 MAX)」）");
            sb.AppendLine("  ·麦克风：单独切默认录音设备。");
            sb.AppendLine("  ·FxSound 预设：把 FxSound 切到某个预设（需要 FxSound 1.2.10 以上）。");
            sb.AppendLine("  ·FxSound 开关：开/关 FxSound 的音频处理，没运行会自动启动。");
            sb.AppendLine("  ·墙纸·暂停 / 墙纸·播放：冻结 / 恢复当前壁纸（显存仍然占着）。");
            sb.AppendLine("  ·墙纸·停止：让 Wallpaper Engine 卸载壁纸，显存会释放；再按播放会重新加载。");
            sb.AppendLine();
            sb.AppendLine("【热键写法】^F2 = Ctrl+F2，^!PgDn = Ctrl+Alt+PgDn，#F3 = Win+F3，F5 = F5。");
            sb.AppendLine("  也可以直接写成 Ctrl+Alt+Q 这种形式；编辑框旁边的【录制】按钮能直接按键录入。");
            sb.AppendLine();
            sb.AppendLine("【配置文件】就在程序旁边：audiomon3tr.txt（制表符分隔，记事本可改）。");
            sb.AppendLine("  第一次运行会自动从旧版 hotkeys 的 config.txt 导入原来的清单。");
            sb.AppendLine();
            sb.AppendLine("【和旧版 hotkeys.exe 共存】两个程序如果绑同一个热键会冲突（后启动的注册不上，");
            sb.AppendLine("  列表「状态」列会红字提示）。建议只留一个在跑。");
            sb.AppendLine();
            sb.AppendLine("【常见问题】");
            sb.AppendLine("  ·列表里没有目标设备：那个设备当前没插/没启用，插好后点「文件 → 重新载入配置」。");
            sb.AppendLine("  ·切不过去：确认设备友好名对得上（下拉里选的就是当前真实名字）。");
            sb.AppendLine("  ·FxSound 开关无效：FxSound 需要 1.2.11 以上（本程序用官方命令行 --power 控制）。");
            sb.AppendLine();
            sb.AppendLine("程序目录：" + AppDir);
            sb.AppendLine("配置文件：" + _configPath);
            return sb.ToString();
        }

        private void AutoDetectPaths(bool save = true)
        {
            string we = WallpaperEngine.Locate(_settings.WePath);
            if (!string.IsNullOrEmpty(we)) _settings.WePath = we;
            string fx = FxSound.LocateExe(_settings.FxExe);
            if (!string.IsNullOrEmpty(fx)) _settings.FxExe = fx;
            if (save) { _txtWe.Text = _settings.WePath; _txtFx.Text = _settings.FxExe; SaveAndApply(false); }
        }

        private void BackupConfig()
        {
            try
            {
                string bak = Path.Combine(AppDir, "backup", "audiomon3tr_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                Directory.CreateDirectory(Path.GetDirectoryName(bak));
                Config.Save(bak, _items, _settings);
                Report("已备份到 " + bak, false);
            }
            catch (Exception ex) { Report("备份失败: " + ex.Message, true); }
        }

        /// <summary>
        /// 把「在任务栏显示本程序图标」立刻应用。
        /// 注意：窗口已经可见时只改 ShowInTaskbar 属性，任务栏按钮有时不会马上消失，
        /// 所以关掉时做一次 Hide/Show（瞬间，不改位置）强制刷新任务栏。
        /// </summary>
        private void ApplyTaskbarIconSetting()
        {
            try
            {
                bool want = _settings.TaskbarIcon;
                if (ShowInTaskbar == want) return;
                ShowInTaskbar = want;
                if (Visible && !want)
                {
                    Hide();
                    Show();
                    Activate();
                }
                Log.Write("任务栏图标: " + (want ? "显示" : "隐藏（只用托盘）"));
            }
            catch (Exception ex) { Log.Write("应用任务栏图标设置失败: " + ex.Message); }
        }

        /// <summary>
        /// 卸载：列出会清掉的东西（含老版本 HotkeysPro 残留），确认后拷一份自己到临时目录执行，
        /// 本进程退出 —— 否则正在运行的 exe 删不掉。
        /// </summary>
        private void DoUninstallUi()
        {
            if (MessageBox.Show(this,
                    Uninstaller.Preview(false) + Environment.NewLine + Environment.NewLine +
                    "确定要卸载并删除本程序吗？",
                    "卸载 AudioMon3tr", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            try
            {
                string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "AudioMon3tr-uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                System.IO.File.Copy(Application.ExecutablePath, tmp, true);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tmp, "--uninstall-silent")
                { UseShellExecute = false, CreateNoWindow = true });
                Quit();
            }
            catch (Exception ex) { Report("启动卸载失败: " + ex.Message, true); }
        }

        private void SaveAndApply(bool toast)
        {
            _settings.WePath = _txtWe.Text.Trim();
            _settings.FxExe = _txtFx.Text.Trim();
            _settings.ClickRowRuns = _chkClickRun.Checked;
            _settings.StartMinimized = _chkStartMin.Checked;
            _settings.ShowToast = _chkToast.Checked;
            _settings.TaskbarIcon = _chkTaskbarIcon != null && _chkTaskbarIcon.Checked;
            _settings.MicAllRoles = _chkMicRoles.Checked;
            _settings.LockOutput = _chkLockOutput == null || _chkLockOutput.Checked;
            _settings.FxAutoStart = _chkFxStartup.Checked;
            try { SavePixelBarToSettings(); } catch { }   // 「花再音响」页的控件也在这里一起落盘
            _settings.RunLevel = (_cmbRunLevel != null && _cmbRunLevel.SelectedIndex == 0) ? AutoStart.RunLevelUser : AutoStart.RunLevelAdmin;
            try { SetStartup(_chkStartup.Checked, _settings.RunLevel); } catch (Exception ex) { Report("写入开机自启失败: " + ex.Message, true); }
            try { FxSound.SetAutoStart(_settings.FxAutoStart); }
            catch (Exception ex) { Report("设置 FxSound 自启失败: " + ex.Message, true); }

            try
            {
                Config.Save(_configPath, _items, _settings);
            }
            catch (Exception ex)
            {
                Report("保存配置失败: " + ex.Message, true);
                return;
            }
            try { ApplyTaskbarIconSetting(); } catch { }

            RefreshDevices();
            Rebind();
            RefreshList();

            // 保存后重写调音配置（保存后重写调音配置）——否则改了预设/链路要等下次热键才生效
            if (IsBuiltinTune())
            {
                try
                {
                    List<string> missS;
                    string eS = WriteTuneConfig(out missS);
                    if (eS != null) Log.Write("保存后重写调音配置失败: " + eS);
                }
                catch (Exception ex) { Log.Write("保存后重写调音配置异常: " + ex.Message); }
            }

            if (toast) Report("已保存 " + _items.Count + " 条，热键已重新挂载", false);
        }

        private void ShowAudioDiagnostics()
        {
            RefreshDevices();
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("输出设备 (" + _outputs.Count + ")：");
            foreach (var e in _outputs) sb.AppendLine("  " + e.Name);
            sb.AppendLine();
            sb.AppendLine("麦克风 (" + _inputs.Count + ")：");
            foreach (var e in _inputs) sb.AppendLine("  " + e.Name);
            sb.AppendLine();
            sb.AppendLine("配对检查：");
            foreach (var it in _items)
            {
                if (it.Type != Kind.Audio) continue;
                string outHit = AudioEndpoints.FindByName(EDataFlow.eRender, it.Device) != null ? "OK" : "找不到";
                string micHit = string.IsNullOrEmpty(it.Mic) ? "(未设置)" :
                    (AudioEndpoints.FindByName(EDataFlow.eCapture, it.Mic) != null ? "OK" : "找不到");
                sb.AppendLine("  " + it.Label + " → 输出:" + outHit + "  麦克风:" + micHit);
            }
            MessageBox.Show(this, sb.ToString(), "音频设备诊断", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void WarnAboutLegacy()
        {
            bool legacyRunning = false, legacyStartup = false;
            try { legacyRunning = Process.GetProcessesByName("hotkeys").Length > 0; } catch { }
            try
            {
                string startup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Hotkeys 管理器.lnk");
                legacyStartup = File.Exists(startup);
            }
            catch { }
            if (!legacyRunning && !legacyStartup) return;

            _hint.Text = "注意：检测到旧版 hotkeys 还在" + (legacyRunning ? "运行" : "自启") +
                         "。两个程序抢同一个热键会失败（状态列红字），建议只留一个。";
            if (_firstRun)
            {
                _legacyWarning =
                    "检测到旧版 hotkeys" + (legacyRunning ? "正在运行" : "") + (legacyStartup ? "（并且设了开机自启）" : "") + "。\r\n\r\n" +
                    "同一个快捷键只能被一个程序占用：旧版占着的 ^F1 ~ ^F11 等，本程序会注册失败，" +
                    "在列表「状态」列显示成红字。\r\n\r\n" +
                    "建议二选一：\r\n" +
                    "  · 退出旧版 hotkeys.exe（右下角托盘图标 → 退出），以后就用本程序；\r\n" +
                    "  · 或者在本程序里给这些项换一批没被占用的热键。\r\n\r\n" +
                    "旧版的自启项在「启动」文件夹的 “Hotkeys 管理器.lnk”，删掉即可。";
            }
        }

        private static void OpenFolder(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = false });
            }
            catch { }
        }

        /// <summary>开机自启：走计划任务（登录时以管理员权限静默启动，不弹 UAC）。</summary>
        public static bool IsStartupEnabled()
        {
            return AutoStart.IsEnabled();
        }

        public static void SetStartup(bool on)
        {
            SetStartup(on, AutoStart.RunLevelAdmin);
        }

        public static void SetStartup(bool on, string runLevel)
        {
            string error;
            if (!AutoStart.Set(on, runLevel, out error) && !string.IsNullOrEmpty(error))
                throw new InvalidOperationException(error);
        }
    }
}
