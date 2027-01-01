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
        public static string AppDir
        {
            get
            {
                try { return Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName); }
                catch { return AppContext.BaseDirectory; }
            }
        }

        private readonly string _configPath;
        private readonly string _legacyPath;
        private readonly List<HotkeyItem> _items = new List<HotkeyItem>();
        private readonly AppSettings _settings = new AppSettings();
        private HotkeyManager _hotkeys;
        private NotifyIcon _tray;

        private ListView _list;
        private Label _status;
        private Label _hint;
        private ListBox _fxList;
        private ListBox _fxOutList;
        private Label _fxState;
        private TextBox _txtWe, _txtFx;
        private CheckBox _chkStartup, _chkClickRun, _chkToast, _chkMicRoles, _chkStartMin, _chkFxStartup, _chkLockOutput, _chkTaskbarIcon;
        private List<AudioEndpoint> _outputs = new List<AudioEndpoint>();
        private List<AudioEndpoint> _inputs = new List<AudioEndpoint>();
        private List<FxPreset> _presets = new List<FxPreset>();
        private FxStatus _fxStatus;
        private readonly Timer _clickTimer = new Timer { Interval = 190 };
        private int _pendingClick = -1;
        private bool _firstRun;
        private string _legacyWarning;

        // ---- 游戏跟随 ----
        private readonly List<GameProfile> _games = new List<GameProfile>();
        private readonly List<DetectedGame> _detected = new List<DetectedGame>();
        private string _gamesPath;
        private ListView _gameList;
        private ListBox _scanList;
        private CheckBox _chkGameFollow;
        private Label _gameHint;
        private Timer _gameTimer;
        private GameProfile _activeGame;
        private GameStateSnapshot _gameSnapshot;
        private bool _gamePaused;
        private bool _gameFirstPoll = true;
        private string _gameSkippedFor = "";
        private int _gameBlurTicks;          // 连续多少次检测到"不在前台"
        private string _gameAppliedDevice = "";   // 套用时用的输出设备（用来发现用户手动改设备）
        private bool _gameUserOverride;            // 用户手动改过设备 → 本次游戏内不再自动管

        // ---- DLC 旋钮接管 ----
        private DlcController _dlc;
        private CheckBox _chkDlcEnabled, _chkDlcFxSync;
        private TextBox _txtDlcKey;
        private NumericUpDown _numDlcStep, _numDlcPx, _numDlcHold;
        private ComboBox _cboDlcPath;
        private Button _btnDlcRecord;
        private bool _dlcRecording;

        // ---- 任务栏后台图标 ----
        private ListView _trayList;
        private Label _trayHint;
        private List<TrayIconEntry> _trayIcons = new List<TrayIconEntry>();

        public MainForm()
        {
            Migration.MigrateConfigFile(AppDir);      // 老的 hotkeyspro.txt → audiomon3tr.txt
            _configPath = Path.Combine(AppDir, "audiomon3tr.txt");
            _legacyPath = Path.GetFullPath(Path.Combine(AppDir, "..", "config.txt"));

            Text = "AudioMon3tr 音频管家";
            // 字体在构建任何控件之前定好，避免后面改 Font 触发 WinForms 的字体自动缩放（会把绝对坐标的页撑坏）；
            // 缩放交给 Dpi 模式处理。
            Font = AppleTheme.Body;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1220, 780);
            MinimumSize = new Size(1000, 640);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = AppIcon.Create();

            BuildUi();
            LoadEverything();
            ApplyAppearance();
        }

        // ---------------- 页面预热：提前创建未显示页的控件句柄，避免首次切页卡顿 ----------------
        private Timer _warmTimer;
        private Queue<Control> _warmQueue;

        private void StartTabWarmUp()
        {
            if (_warmTimer != null || _tabs == null) return;
            _warmQueue = new Queue<Control>();
            foreach (TabPage p in _tabs.TabPages)
            {
                _warmQueue.Enqueue(p);
                CollectWarmControls(p);
            }
            _warmTimer = new Timer { Interval = 30 };
            _warmTimer.Tick += (s, e) => { try { WarmTick(); } catch { } };
            _warmTimer.Start();
            Log.Write("页面预热: 开始（共 " + _warmQueue.Count + " 个控件）");
        }

        private void CollectWarmControls(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                _warmQueue.Enqueue(c);
                CollectWarmControls(c);
            }
        }

        private void WarmTick()
        {
            if (_warmQueue == null || _warmQueue.Count == 0)
            {
                if (_warmTimer != null) _warmTimer.Stop();
                Log.Write("页面预热: 完成");
                return;
            }
            var sw = Stopwatch.StartNew();
            while (_warmQueue.Count > 0 && sw.ElapsedMilliseconds < 20)
            {
                Control c = _warmQueue.Dequeue();
                if (c.IsDisposed) continue;
                try { if (!c.IsHandleCreated) _ = c.Handle; } catch { }
            }
        }

        /// <summary>按配置套用明暗外观（system/light/dark）。</summary>
        private void ApplyAppearance()
        {
            try
            {
                AppleTheme.SetMode(_settings != null ? _settings.UiTheme : "system");
                AppleTheme.Refresh(this);
                if (_tabs != null)
                {
                    _tabs.SyncThemeSegment();
                    _tabs.PerformLayout();
                }
            }
            catch (Exception ex) { Log.Write("应用外观失败: " + ex.Message); }
        }

        // ============================ 界面 ============================
        private Panel _statusBar;

        private void BuildUi()
        {
            // 主容器：两行（macOS 设置式外壳占满 + 底部精致状态栏），全部 Dock 驱动。
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(0, 0, 0, 0)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));

            // macOS Sequoia 设置式外壳：左侧搜索/导航/外观分段 + 右侧标题工具栏与内容区
            _tabs = new AppleShell { Dock = DockStyle.Fill };
            _tabs.ConfigureHeaderActions(
                onSave: () => SaveAndApply(true),
                onReload: () => LoadEverything(),
                onOpenFolder: () => OpenFolder(AppDir),
                onResetLayout: () => ResetWindowLayout(),
                onDiagnostics: () => ShowAudioDiagnostics(),
                onHelp: () => SelectTabByText("说明"),
                onQuit: () => Quit());
            _tabs.ThemeModeRequested += mode =>
            {
                try
                {
                    if (_settings != null)
                    {
                        _settings.UiTheme = AppleTheme.Normalize(mode);
                        try { Config.Save(_configPath, _items, _settings); } catch { }
                    }
                    ApplyAppearance();
                }
                catch { }
            };
            root.Controls.Add(_tabs, 0, 0);

            _tabs.TabPages.Add(BuildItemsTab());
            _tabs.TabPages.Add(BuildFxTab());
            _tabs.TabPages.Add(BuildTuningTab());
            _tabs.TabPages.Add(BuildPixelBarTab());
            _tabs.TabPages.Add(BuildPowerTab());
            _tabs.TabPages.Add(BuildGamesTab());
            _tabs.TabPages.Add(BuildDlcTab());
            _tabs.TabPages.Add(BuildWidgetTab());
            _tabs.TabPages.Add(BuildTrayTab());
            _tabs.TabPages.Add(BuildSettingsTab());
            _tabs.TabPages.Add(BuildHelpTab());
            _tabs.SelectedIndexChanged += (s, e) =>
            {
                try
                {
                    if (_tabs.SelectedTab != null && _tabs.SelectedTab.Text == "托盘" && _trayList != null && _trayList.Items.Count == 0)
                        LoadTrayIcons();
                }
                catch { }
            };

            _statusBar = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = AppleTheme.HeaderBar,
                Tag = "apple:keepbg",
                Padding = new Padding(14, 0, 14, 0)
            };
            _statusBar.Paint += (s, e) =>
            {
                using (var pen = new Pen(AppleTheme.BorderSoft))
                    e.Graphics.DrawLine(pen, 0, 0, _statusBar.Width, 0);
            };
            _status = new Label
            {
                Dock = DockStyle.Fill,
                Text = "就绪",
                TextAlign = ContentAlignment.MiddleLeft,
                Font = AppleTheme.Small,
                ForeColor = AppleTheme.TextSecondary,
                BackColor = Color.Transparent
            };
            _statusBar.Controls.Add(_status);
            root.Controls.Add(_statusBar, 0, 1);

            Controls.Add(root);
            root.BringToFront();

            // 统一套用 AudioMon3tr Apple Design System
            AppleTheme.Apply(this);
            AppleTheme.Changed += (s2, e2) =>
            {
                try
                {
                    if (_statusBar != null) { _statusBar.BackColor = AppleTheme.HeaderBar; _statusBar.Invalidate(); }
                    AppleTheme.Refresh(this);
                }
                catch { }
            };
        }


        /// <summary>
        /// 把窗口恢复成设计尺寸并强制重排一次。
        /// 跨屏（两块屏 DPI 不同）拖动时，WinForms 有时会把页签挤成一条缝，用这个一键恢复。
        /// </summary>
        private void ResetWindowLayout()
        {
            try
            {
                if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                SuSuspendResize();
                ClientSize = new Size(1220, 780);
                MinimumSize = new Size(1000, 640);
                PerformLayout();
                foreach (Control c in Controls) { try { c.PerformLayout(); } catch { } }
                ResumeResize();
                Report("已重置窗口大小与布局", false);
            }
            catch (Exception ex) { Report("重置布局失败: " + ex.Message, true); }
        }

        private void SuSuspendResize()
        {
            try
            {
                SuspendLayout();
            }
            catch { }
        }

        private void ResumeResize()
        {
            try
            {
                ResumeLayout(true);
                if (_tabs != null) { _tabs.PerformLayout(); }
                Refresh();
            }
            catch { }
        }

        /// <summary>跨屏/DPI 变化后重新排一次版（Windows 会走这里）。</summary>
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            BeginInvoke((Action)(() =>
            {
                try
                {
                    PerformLayout();
                    if (_tabs != null) _tabs.PerformLayout();
                    Log.Write("DPI 变化，已重新排版");
                }
                catch { }
            }));
        }

        private AppleShell _tabs;




        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        /// <summary>某个进程现在是不是前台窗口的进程（用来判断游戏有没有被切出去）。</summary>
        private static bool IsForegroundPid(uint pid)
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return false;
                uint fg;
                GetWindowThreadProcessId(h, out fg);
                return fg == pid;
            }
            catch { return false; }
        }

        // ============================ 游戏跟随 ============================














        // ---------------- 监视 ----------------
        private bool _fxGoneCorrected;
        private int _saneTicks;



        /// <summary>游戏的任意一个同名进程是不是当前前台（游戏常有好几个进程）。</summary>


        /// <summary>
        /// 兜底纠偏：FxSound 处于"关"（或进程根本没在跑）却还占着系统默认设备时，
        /// 把默认设备拨回它设置里记的那台真实设备。
        /// 实测：FxSound 关着但进程还在时，默认设备会在真实设备和它的虚拟设备之间反复跳，
        /// 听起来就是"声音在两个设备之间来回切"。
        /// </summary>

        /// <summary>这条游戏配置是不是"只在某台输出设备上才生效"。</summary>

        /// <summary>游戏启动：先记下当前状态，再套用这份配置。</summary>

        /// <summary>恢复到启动前的状态（游戏退出 / 切出窗口时用）。</summary>




        /// <summary>当前“实际在用”的输出设备名（FxSound 开着就是它的输出，否则是系统默认）。</summary>

        // ============================ DLC 旋钮接管 ============================






        /// <summary>按当前配置重建 DLC 控制器（它自己用键盘钩子听"按住/松开"）。</summary>

        // ============================ 任务栏后台图标 ============================

        private bool _trayUpdating;








        // ============================ 载入 / 保存 ============================
        private void LoadEverything()
        {
            _settings.WePath = "";
            _settings.FxExe = "";
            bool existing = File.Exists(_configPath);
            RefreshDevices();                 // 先枚举设备，默认清单才有内容
            if (!existing)
            {
                _firstRun = true;
                if (Config.TryImportLegacy(_legacyPath, _items))
                {
                    if (!_items.Exists(i => i.Type == Kind.FxToggle))
                        _items.Add(new HotkeyItem { Label = "FxSound 开关", Type = Kind.FxToggle, Hotkey = "" });
                }
                else
                {
                    BuildDefaultItems();
                }
                AutoDetectPaths(false);
                Config.Save(_configPath, _items, _settings);
            }
            else
            {
                Config.Load(_configPath, _items, _settings);
                try { ApplyTaskbarIconSetting(); } catch { }
                AutoDetectPaths(false);
            }

            try { _presets = FxSound.GetPresets(FxSound.LocateExe(_settings.FxExe)); }
            catch { _presets = new List<FxPreset>(); }
            Rebind();
            RefreshList();
            try { ReloadTuneDevices(); RefreshTuneStatus(); } catch (Exception ex) { Log.Write("刷新调音设备失败: " + ex.Message); }

            _txtWe.Text = _settings.WePath;
            _txtFx.Text = _settings.FxExe;
            _chkClickRun.Checked = _settings.ClickRowRuns;
            _chkStartMin.Checked = _settings.StartMinimized;
            _chkToast.Checked = _settings.ShowToast;
            if (_chkTaskbarIcon != null) _chkTaskbarIcon.Checked = _settings.TaskbarIcon;
            _chkMicRoles.Checked = _settings.MicAllRoles;
            if (_chkLockOutput != null) _chkLockOutput.Checked = _settings.LockOutput;
            try { AutoStart.MigrateIfNeeded(); } catch (Exception ex) { Log.Write("开机自启迁移失败: " + ex.Message); }
            _chkStartup.Checked = IsStartupEnabled();
            try { LoadPixelBarFromSettings(); } catch (Exception ex) { Log.Write("回填花再音响设置失败: " + ex.Message); }
            try { RebindPowerHotkeys(); } catch (Exception ex) { Log.Write("挂载电源热键失败: " + ex.Message); }
            try { RefreshPowerAsync(false); } catch { }
            try { _chkFxStartup.Checked = FxSound.IsAutoStartEnabled(); } catch { }

            // DLC 页的控件在这里回填（页签比配置先建出来，不填就一直是默认值）
            if (_chkDlcEnabled != null)
            {
                _chkDlcEnabled.Checked = _settings.DlcEnabled;
                _txtDlcKey.Text = _settings.DlcHotkey ?? "";
                _numDlcStep.Value = Math.Max(_numDlcStep.Minimum, Math.Min(_numDlcStep.Maximum, _settings.DlcWheelStep));
                _numDlcPx.Value = Math.Max(_numDlcPx.Minimum, Math.Min(_numDlcPx.Maximum, _settings.DlcFinePx));
                _chkDlcFxSync.Checked = _settings.DlcFxSync;
                _numDlcHold.Value = Math.Max(_numDlcHold.Minimum, Math.Min(_numDlcHold.Maximum, _settings.DlcHoldMs));
                _cboDlcPath.SelectedIndex = _settings.DlcUseKeys ? 0 : 1;
            }

            try { SyncWidgetCheckboxes(); } catch (Exception ex) { Log.Write("回填小组件勾选失败: " + ex.Message); }
            WarnAboutLegacy();
            RefreshFx(false);   // 启动时不要 spawn FxSound（它一启动就会抢一次默认设备，声音会跳）

            // 游戏跟随：读配置 + 起监视
            _gamesPath = Path.Combine(AppDir, "games.txt");
            LoadGames();
            RefreshGameList();
            _gameFirstPoll = true;
            if (_gameTimer == null)
            {
                _gameTimer = new Timer { Interval = 2000 };
                _gameTimer.Tick += GameTimer_Tick;
            }
            _gameTimer.Enabled = true;
            FxSound.ExitWhenOff = _settings.FxExitWhenOff;
            RebuildDlc();
            Task.Run(() =>
            {
                try
                {
                    var found = GameScanner.ScanAll();
                    if (found.Count == 0) return;
                    Ui(() =>
                    {
                        if (_detected.Count > 0) return;      // 用户已经手动扫过了
                        _detected.Clear();
                        _detected.AddRange(found);
                        _scanList.BeginUpdate();
                        _scanList.Items.Clear();
                        foreach (var g in _detected) _scanList.Items.Add(g);
                        _scanList.EndUpdate();
                    });
                }
                catch { }
            });

            // 内置调音模式下，启动就把 FxSound 清掉：它只要运行就会把默认设备抢回自己的虚拟设备，
            // 挂在我们物理设备上的 Equalizer APO 就永远轮不到。
            // 启动时应用 FxSound 自启（启动时应用 FxSound 自启）：内置模式必须让它别开机抢设备
            try
            {
                if (IsBuiltinTune() && _settings.FxAutoStart)
                {
                    _settings.FxAutoStart = false;
                    Config.Save(_configPath, _items, _settings);
                    Log.Write("内置模式：已把 FxSound 开机自启关掉");
                }
                FxSound.SetAutoStart(_settings.FxAutoStart);
            }
            catch (Exception ex) { Log.Write("应用 FxSound 自启失败: " + ex.Message); }

            try { EnsureFxNotRunningForBuiltin(true); } catch { }
            // 开机默认设备：把默认输出还回"上次用的那台物理设备"（内置模式才管）
            try
            {
                if (IsBuiltinTune() && !string.IsNullOrEmpty(_settings.LastPhysicalOutput))
                {
                    // 上次那台设备可能已经拔掉了（用户实测拔了 USB 耳机后整台机器静音）：先换成兜底设备
                    string want0 = _settings.LastPhysicalOutput;
                    if (!AudioEndpoints.OutputExists(want0))
                    {
                        string fb0 = ResolveFallbackOutput(want0);
                        Log.Write("开机默认设备: 上次那台「" + want0 + "」已经不在设备列表里（拔掉了？）→ 改用「" +
                                  (string.IsNullOrEmpty(fb0) ? "(不动)" : fb0) + "」");
                        want0 = fb0;
                    }
                    if (string.IsNullOrEmpty(want0))
                    {
                        // 没有可用目标：别 return（后面还有角色统一/OBS 挂载等初始化）
                        Log.Write("开机默认设备: 找不到可用的兜底设备，这次不动默认设备");
                    }
                    else
                    {
                        _lastPhysicalOutput = want0;   // 输出锁定的目标从这里开始守
                        string cur0 = AudioEndpoints.GetDefaultName(EDataFlow.eRender);
                        bool need = string.IsNullOrEmpty(cur0) ||
                                    cur0.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    !string.Equals(cur0, want0, StringComparison.OrdinalIgnoreCase);
                        if (need)
                        {
                            Log.Write("开机默认设备: 当前「" + (string.IsNullOrEmpty(cur0) ? "空" : cur0) +
                                      "」→ 要还回「" + want0 + "」");
                            bool ok0 = AudioEndpoints.SetDefaultByNameRetry(EDataFlow.eRender, want0, true, 5, 300);
                            Log.Write("开机默认设备: " + (ok0 ? "已还回" : "还回失败（启动后音频守护会再试）"));
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("开机默认设备恢复失败: " + ex.Message); }

            // 角色漂移检查（角色漂移）——Windows 常把"通信"角色单独指到别的设备上
            try
            {
                if (IsBuiltinTune())
                {
                    string u = AudioEndpoints.UnifyRolesIfNeeded();
                    if (!string.IsNullOrEmpty(u)) Log.Write("角色统一: " + u);
                }
            }
            catch (Exception exU) { Log.Write("角色统一失败: " + exU.Message); }

            try { AudioEndpoints.EnsureDefaultNamePoller(); } catch (Exception exP) { Log.Write("启动默认设备轮询失败: " + exP.Message); }
            try { StartAudioGuard(); } catch (Exception ex) { Log.Write("启动音频守护失败: " + ex.Message); }
            try { StartUiWatchdog(); } catch { }
            try { PixelBarSync.Start(_settings); } catch (Exception ex) { Log.Write("启动花再音响同步失败: " + ex.Message); }
            try { StartEapoCheck(); } catch { }
            // 开机时 FxSound 可能比我们晚起来，5 秒和 25 秒各补一次检查
            try
            {
                var t5 = new Timer { Interval = 5000 };
                t5.Tick += (s5, e5) => { t5.Stop(); t5.Dispose(); try { AudioGuardTick(); } catch { } };
                t5.Start();
                var t25 = new Timer { Interval = 25000 };
                t25.Tick += (s25, e25) => { t25.Stop(); t25.Dispose(); try { AudioGuardTick(); } catch { } };
                t25.Start();
            }
            catch { }

            // OBS 录制控制：挂 Alt+F9（短按 开始/暂停/继续，双击 停止，长按 打开录制目录）
            try { HookObsEvents(); RegisterObsHotkey(); EnsureObsStarted(); } catch (Exception ex) { Log.Write("挂 OBS 热键失败: " + ex.Message); }

            // 纠正自相矛盾的链路配置（fxDsp/freeVst 只在内置调音模式下有意义）
            try
            {
                if (!string.Equals(_settings.TuneEngine, "builtin", StringComparison.OrdinalIgnoreCase) &&
                    (_settings.FxDsp || _settings.FreeVst))
                {
                    Log.Write("纠正配置: tuneEngine=" + _settings.TuneEngine + " 但 fxDsp/freeVst 开着 → 强制回 builtin");
                    _settings.TuneEngine = "builtin";
                    try { Config.Save(_configPath, _items, _settings); } catch { }
                }
            }
            catch { }

            // 启动同步：开了 FxSound DSP 就确保 EAPO 配置里有 VSTPlugin、参数文件也是最新的
            try
            {
                {
                    List<string> missStart;
                    string eStart = WriteTuneConfig(out missStart);
                    if (eStart == null) Log.Write("启动同步调音配置: OK（链路=" + GlobalChainName() + "）");
                    else Log.Write("启动同步调音配置失败: " + eStart);
                }
            }
            catch (Exception ex) { Log.Write("启动同步调音配置异常: " + ex.Message); }

            // 恢复任务栏媒体控件（恢复任务栏媒体控件）
            try { if (_settings.TaskbarWidget) ToggleTaskbarWidget(true); } catch (Exception exT) { Log.Write("任务栏控件启动失败: " + exT.Message); }

            // 恢复迷你面板（恢复迷你面板）
            try { if (_settings.LitePanel) ToggleLitePanel(true); } catch (Exception exL2) { Log.Write("迷你面板启动失败: " + exL2.Message); }

            // 恢复任务栏歌词条（恢复任务栏歌词条）
            try { if (_settings.LyricsWidget) ToggleLyricsWidget(true); } catch (Exception exL) { Log.Write("歌词条启动失败: " + exL.Message); }

            Log.Write("启动链路: " + GlobalChainName() + "  (tuneEngine=" + _settings.TuneEngine + ", fxDsp=" + (_settings.FxDsp?"1":"0") + ", freeVst=" + (_settings.FreeVst?"1":"0") + ")");
            Log.Write("==== 启动完成: 共 " + _items.Count + " 条, 配置=" + _configPath +
                      ", FxSound=" + _settings.FxExe + ", WallpaperEngine=" + _settings.WePath +
                      ", 游戏跟随=" + (_settings.GameFollow ? "开" : "关") + "(" + _games.Count + " 条) ====");
        }

        private void BuildDefaultItems()
        {
            foreach (var e in _outputs)
                _items.Add(new HotkeyItem { Label = e.Name, Type = Kind.Audio, Hotkey = "", Device = e.Name });
            foreach (var e in _inputs)
                _items.Add(new HotkeyItem { Label = e.Name, Type = Kind.Mic, Hotkey = "", Device = e.Name });
            _items.Add(new HotkeyItem { Label = "FxSound 开关", Type = Kind.FxToggle, Hotkey = "" });
            _items.Add(new HotkeyItem { Label = "墙纸-暂停", Type = Kind.WallPause, Hotkey = "^PgDn" });
            _items.Add(new HotkeyItem { Label = "墙纸-播放", Type = Kind.WallPlay, Hotkey = "^PgUp" });
        }


        private void RefreshDevices()
        {
            try { _outputs = AudioEndpoints.Outputs(); } catch { _outputs = new List<AudioEndpoint>(); }
            try { _inputs = AudioEndpoints.Inputs(); } catch { _inputs = new List<AudioEndpoint>(); }
        }



        // ============================ 热键 ============================
        private void Rebind()
        {
            if (_hotkeys == null)
                _hotkeys = new HotkeyManager();
            _hotkeys.UnregisterAll();
            int okCount = 0;
            foreach (var it in _items)
            {
                it.HotkeyRegistered = false;
                it.HotkeyError = "";
                if (string.IsNullOrEmpty(it.Hotkey)) continue;
                var spec = HotkeyUtil.Parse(it.Hotkey);
                if (!spec.Ok) { it.HotkeyError = "热键无效: " + spec.Error; continue; }
                var captured = it;
                string err;
                if (_hotkeys.Register(it.Hotkey, () => RunUserHotkey(captured), out err)) { it.HotkeyRegistered = true; okCount++; }
                else it.HotkeyError = err;
            }
            Log.Write("挂载热键: 成功 " + okCount + " 条");
            foreach (var it in _items)
                if (!string.IsNullOrEmpty(it.HotkeyError))
                    Log.Write("  热键失败 [" + it.Label + " " + it.Hotkey + "]: " + it.HotkeyError);
        }

        // ============================ 列表 ============================








        private void Ui(Action action)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() => { try { action(); } catch { } }));
            }
            catch { }
        }








        // ============================ 执行 ============================


        /// <summary>按项目设置处理 FxSound：开关电源 → 切输出设备 → 切预设。</summary>






        // ============================ FxSound 页 ============================









        // ============================ 诊断 ============================



        // ============================ 托盘 / 生命周期 ============================

        /// <summary>
        /// 开机自启那一份实例（带 --tray）在头 30 秒里替 FxSound 看着点：
        /// 只要有别的东西把它的主窗口弄到前台（比如 Windows 的"登录后重启应用"），就把它收回托盘。
        /// 手动双击启动时不做这件事，免得你在调 FxSound 设置时被抢走窗口。
        /// </summary>







        // ============================ 开机自启 ============================
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "AudioMon3tr";


    }
}
