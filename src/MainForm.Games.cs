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
        private TabPage BuildGamesTab()
        {
            var page = new TabPage("游戏") { Padding = new Padding(3) };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 3,
                Padding = new Padding(8, 8, 8, 4)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64f));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));

            _gameList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false
            };
            _gameList.Columns.Add("游戏", 108);
            _gameList.Columns.Add("进程", 86);
            _gameList.Columns.Add("预设", 84);
            _gameList.Columns.Add("输出设备", 106);
            _gameList.Columns.Add("麦克风", 92);
            _gameList.Columns.Add("电源", 44);
            _gameList.Columns.Add("状态", 48);
            _gameList.DoubleClick += (s2, e2) => EditGame();
            layout.Controls.Add(PaneWithTitle("已跟随的游戏（双击编辑）", _gameList), 0, 0);

            _scanList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            _scanList.DoubleClick += (s2, e2) => AddFromScan();
            layout.Controls.Add(PaneWithTitle("本机扫描到的游戏（双击添加）", _scanList), 1, 0);

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 6, 0, 0)
            };
            AddGameButton(flow, "扫描本机游戏", 118, () => ScanGames());
            AddGameButton(flow, "添加选中项", 98, () => AddFromScan());
            AddGameButton(flow, "手动选 exe", 98, () => AddManual());
            AddGameButton(flow, "编辑", 66, () => EditGame());
            AddGameButton(flow, "删除", 66, () => DeleteGame());
            AddGameButton(flow, "立即套用测试", 108, () => TestApplyGame());
            layout.Controls.Add(flow, 0, 1);
            layout.SetColumnSpan(flow, 2);

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0)
            };
            _chkGameFollow = new CheckBox
            {
                Text = "启用游戏自动跟随",
                AutoSize = true,
                Checked = _settings.GameFollow,
                Margin = new Padding(0, 6, 14, 0)
            };
            _chkGameFollow.CheckedChanged += (s2, e2) => { _settings.GameFollow = _chkGameFollow.Checked; SaveAndApply(false); };
            bottom.Controls.Add(_chkGameFollow);
            _gameHint = new Label
            {
                AutoSize = true,
                ForeColor = Color.Gray,
                Margin = new Padding(0, 7, 0, 0),
                Text = "游戏启动时自动套用配置，退出时恢复到启动前的状态（2 秒检测一次）"
            };
            bottom.Controls.Add(_gameHint);
            layout.Controls.Add(bottom, 0, 2);
            layout.SetColumnSpan(bottom, 2);

            page.Controls.Add(layout);
            return page;
        }

        private static Control PaneWithTitle(string title, Control inner)
        {
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 8, 0) };
            var lbl = new Label { Dock = DockStyle.Top, Height = 22, Text = title, ForeColor = Color.FromArgb(60, 60, 60) };
            inner.Dock = DockStyle.Fill;
            panel.Controls.Add(lbl);
            panel.Controls.Add(inner);
            lbl.BringToFront();
            return panel;
        }

        private static void AddGameButton(Control parent, string text, int w, Action act)
        {
            var btn = new Button { Text = text, Size = new Size(w, 30), Margin = new Padding(3, 0, 3, 0) };
            btn.Click += (s, e) => act();
            parent.Controls.Add(btn);
        }

        private void LoadGames()
        {
            try { GameConfig.Load(_gamesPath, _games); }
            catch (Exception ex) { Log.Write("读 games.txt 失败: " + ex.Message); }
        }

        private void SaveGames(bool toast = false)
        {
            try
            {
                GameConfig.Save(_gamesPath, _games);
                RefreshGameList();
                if (toast) Report("游戏跟随配置已保存（" + _games.Count + " 条）", false);
            }
            catch (Exception ex) { Report("保存 games.txt 失败: " + ex.Message, true); }
        }

        private void RefreshGameList()
        {
            if (_gameList == null) return;
            _gameList.BeginUpdate();
            _gameList.Items.Clear();
            foreach (var g in _games)
            {
                var lvi = new ListViewItem(g.Name);
                lvi.SubItems.Add(g.ProcessName);
                lvi.SubItems.Add(string.IsNullOrEmpty(g.FxPreset) ? "—" : g.FxPreset);
                lvi.SubItems.Add(string.IsNullOrEmpty(g.OnlyDevice)
                    ? (string.IsNullOrEmpty(g.Device) ? "保持" : g.Device)
                    : "仅当 " + g.OnlyDevice);
                lvi.SubItems.Add(string.IsNullOrEmpty(g.Mic) ? "保持" : g.Mic);
                lvi.SubItems.Add(g.FxPower == "on" ? "开" : g.FxPower == "off" ? "关" : "自动");
                bool isActive = _activeGame != null && ReferenceEquals(_activeGame, g);
                lvi.SubItems.Add(!g.Enabled ? "停用" : isActive ? (_gamePaused ? "后台/已回退" : "运行中") : "启用");
                if (_activeGame != null && ReferenceEquals(_activeGame, g)) lvi.ForeColor = Color.SeaGreen;
                else if (!g.Enabled) lvi.ForeColor = Color.DimGray;
                _gameList.Items.Add(lvi);
            }
            _gameList.EndUpdate();
            if (_gameHint != null)
                _gameHint.Text = "游戏启动时自动套用配置，退出时恢复到启动前的状态（2 秒检测一次）"
                               + (_games.Count == 0 ? "   —— 还没有配置，点【扫描本机游戏】开始" : "");
        }

        private void ScanGames()
        {
            Report("正在扫描本机游戏…", false);
            Task.Run(() =>
            {
                var found = GameScanner.ScanAll();
                Ui(() =>
                {
                    _detected.Clear();
                    _detected.AddRange(found);
                    _scanList.BeginUpdate();
                    _scanList.Items.Clear();
                    foreach (var g in _detected) _scanList.Items.Add(g);
                    _scanList.EndUpdate();
                    Report(found.Count > 0
                        ? ("扫描到 " + found.Count + " 个游戏，在右边列表里双击即可添加")
                        : "没扫描到游戏（可以在 Steam/Epic 之外用【手动选 exe】）", found.Count == 0);
                });
            });
        }

        private void AddFromScan()
        {
            if (_scanList.SelectedItem == null) { Report("先在右边选一个扫描到的游戏", true); return; }
            var d = _scanList.SelectedItem as DetectedGame;
            if (d == null) return;
            string pn = System.IO.Path.GetFileName(d.Exe);
            if (_games.Exists(x => string.Equals(x.ProcessName, pn, StringComparison.OrdinalIgnoreCase)))
            { Report("「" + d.Name + "」已经在列表里了", true); return; }
            var g = new GameProfile { Name = d.Name, Exe = d.Exe, FxPower = "" };
            if (ShowGameDialog(g)) { _games.Add(g); SaveGames(true); }
        }

        private void AddManual()
        {
            using (var dlg = new System.Windows.Forms.OpenFileDialog { Filter = "游戏程序|*.exe|所有程序|*.exe", Title = "选择游戏的主程序" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var g = new GameProfile
                {
                    Name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName),
                    Exe = dlg.FileName
                };
                if (ShowGameDialog(g)) { _games.Add(g); SaveGames(true); }
            }
        }

        private void EditGame()
        {
            int i = GameSelectedIndex();
            if (i < 0) { Report("先选中一条", true); return; }
            var g = _games[i].Clone();
            if (ShowGameDialog(g)) { _games[i] = g; SaveGames(true); }
        }

        private void DeleteGame()
        {
            int i = GameSelectedIndex();
            if (i < 0) { Report("先选中一条", true); return; }
            if (MessageBox.Show(this, "删除「" + _games[i].Name + "」的跟随配置？", "确认", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            _games.RemoveAt(i);
            SaveGames(true);
        }

        private int GameSelectedIndex()
        {
            if (_gameList == null || _gameList.SelectedIndices.Count == 0) return -1;
            return _gameList.SelectedIndices[0];
        }

        private bool ShowGameDialog(GameProfile g)
        {
            RefreshDevices();
            if (_presets == null || _presets.Count == 0)
            {
                try { _presets = FxSound.GetPresets(FxSound.LocateExe(_settings.FxExe)); } catch { }
            }
            using (var dlg = new GameProfileDialog(g, _outputs, _inputs, _presets))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result == null) return false;
                var r = dlg.Result;
                g.Name = r.Name; g.Exe = r.Exe; g.FxPreset = r.FxPreset;
                g.Device = r.Device; g.Mic = r.Mic; g.FxPower = r.FxPower; g.Enabled = r.Enabled;
                g.FocusRevert = r.FocusRevert;
                g.OnlyDevice = r.OnlyDevice;
                return true;
            }
        }

        private void TestApplyGame()
        {
            int i = GameSelectedIndex();
            if (i < 0) { Report("先选中一条再测试", true); return; }
            ApplyGameProfile(_games[i], true);
        }

        // 进程快照：由后台线程每 2 秒刷一次，UI 线程只读。
        // 为什么改：原来每 2 秒在 UI 线程里 Process.GetProcesses()（300 多个进程）——
        // 一次几十毫秒的阻塞，用户能感觉到"隔一会儿卡一下鼠标"。
        private volatile Dictionary<string, int> _procSnapshot = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private volatile bool _procScanBusy;

        private void RefreshProcSnapshot()
        {
            if (_procScanBusy) return;
            _procScanBusy = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in Process.GetProcesses())
                    {
                        try { d[p.ProcessName] = p.Id; } catch { }
                    }
                    _procSnapshot = d;
                }
                catch { }
                finally { _procScanBusy = false; }
            });
        }

        private void GameTimer_Tick(object sender, EventArgs e)
        {
            if (!_settings.GameFollow) return;
            if (_games.Count == 0) return;

            RefreshProcSnapshot();
            var running = _procSnapshot;
            if (running == null || running.Count == 0) return;

            GameProfile hit = null;
            int hitPid = 0;
            foreach (var g in _games)
            {
                if (!g.Enabled) continue;
                string pn = System.IO.Path.GetFileNameWithoutExtension(g.ProcessName);
                int pid;
                if (pn.Length > 0 && running.TryGetValue(pn, out pid)) { hit = g; hitPid = pid; break; }
            }

            // 游戏在跑 → 本程序的后台动作全部熄火（小组件重绘/抢顶层、媒体轮询、输出锁定、复核子进程）
            SetGameMode(hit != null);

            if (_gameFirstPoll)
            {
                _gameFirstPoll = false;
                if (hit != null)
                {
                    _activeGame = hit;
                    _gamePaused = true;          // 已经在跑（启动前就开着）：只记录，不主动改
                    RefreshGameList();
                    Log.Write("检测到游戏已在运行: " + hit.Name + "（不主动套用）");
                }
                return;
            }

            // ---- 没在跑：收尾 ----
            if (hit == null)
            {
                if (_activeGame != null)
                {
                    var g = _activeGame;
                    bool takenOver = _gameUserOverride;
                    _activeGame = null;
                    _gamePaused = false;
                    _gameBlurTicks = 0;
                    _gameUserOverride = false;
                    _gameAppliedDevice = "";
                    if (takenOver)
                    {
                        // 用户在游戏中途自己改过音频（按 ^F5 切耳机、或在系统设置里改过）：
                        // 退出时绝不能拿"游戏开始前"的快照去覆盖他的选择，
                        // 否则就是"打完游戏自己跳回音响"。
                        _gameSnapshot = null;
                        ClearGameTune();
                        Log.Write("游戏退出 [" + g.Name + "] → 用户已手动接管过音频，不回退（保留当前设置）");
                    }
                    else
                    {
                        RevertSnapshot("游戏退出 [" + g.Name + "]", true);
                    }
                    RefreshGameList();
                }
                return;
            }

            // ---- 换了一个游戏：先把上一个收掉 ----
            if (_activeGame != null && !ReferenceEquals(hit, _activeGame))
            {
                if (_gameUserOverride)
                {
                    _gameSnapshot = null;
                    Log.Write("切换到另一个游戏 [" + _activeGame.Name + " → " + hit.Name +
                              "] → 用户已手动接管过音频，不回退");
                }
                else
                {
                    RevertSnapshot("切换到另一个游戏 [" + _activeGame.Name + " → " + hit.Name + "]", true);
                }
                _activeGame = null;
                _gamePaused = false;
            }

            string pname = System.IO.Path.GetFileNameWithoutExtension(hit.ProcessName);
            bool fg = IsForegroundAmong(pname);

            // ---- 用户已经手动接管（按过切音频热键）→ 本次游戏内彻底放手，什么都别做 ----
            // 必须放在「设备不再是 X → 回退」之前：否则用户切到耳机就被判成"设备不对"而回退，
            // 结果把 FxSound 又打开、设备改回去。
            if (_gameUserOverride)
            {
                if (fg) _gameBlurTicks = 0;
                return;
            }

            // ---- 刚进入这个游戏 ----
            if (_activeGame == null)
            {
                if (!GameDeviceMatches(hit))
                {
                    // 只在特定设备上生效的配置：当前设备不对 → 什么都不做（也不占着活动状态）
                    if (_gameSkippedFor != hit.Name)
                    {
                        _gameSkippedFor = hit.Name;
                        Log.Write("游戏 [" + hit.Name + "] 只在「" + hit.OnlyDevice + "」上生效，当前是「" +
                                  EffectiveOutputName() + "」→ 不套用");
                    }
                    _activeGame = null;
                    _gamePaused = false;
                    return;
                }
                _gameSkippedFor = "";
                _activeGame = hit;
                if (hit.FocusRevert && !fg)
                {
                    // 游戏在后台（还在加载 / 被别的窗口挡着）：先不动，等它真的到前台
                    _gamePaused = true;
                    Log.Write("游戏在后台运行 [" + hit.Name + "] → 等它到前台再套用");
                    RefreshGameList();
                    return;
                }
                _gamePaused = false;
                ApplyGameProfile(hit, true);
                RefreshGameList();
                return;
            }

            // ---- 已在跟踪：设备条件不满足了（比如打游戏时从音响切到耳机）→ 立刻回退 ----
            if (!GameDeviceMatches(hit))
            {
                var gone = _activeGame;
                _activeGame = null;
                _gamePaused = false;
                RevertSnapshot("设备不再是 [" + hit.OnlyDevice + "]（" + gone.Name + "）", true);
                RefreshGameList();
                return;
            }

            // ---- 输出设备被手动改过（按了热键、或在系统设置里改）→ 本次游戏内彻底放手 ----
            // 用「实际套用时用的那台设备」来比，而不是配置里写的 Device：
            // CS2 这类配置 输出=空，实际套用的是当时的默认设备（花再），以前拿空字符串比就永远发现不了。
            if (!_gamePaused && !string.IsNullOrEmpty(_gameAppliedDevice))
            {
                string cur = EffectiveOutputName();
                if (!string.IsNullOrEmpty(cur) &&
                    cur.IndexOf(_gameAppliedDevice, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    _gameUserOverride = true;
                    Log.Write("检测到输出设备被手动改成了「" + cur + "」（游戏用的是「" + _gameAppliedDevice +
                              "」）→ 本次游戏不再自动切换，退出时也不回退");
                    return;
                }
            }

            // ---- 已在跟踪：按"要不要跟着前台走"决定套用/回退（带防抖，避免抖动来回切）----
            if (hit.FocusRevert)
            {
                if (!fg)
                {
                    _gameBlurTicks++;
                    if (_gameBlurTicks >= 2 && !_gamePaused)
                    {
                        _gamePaused = true;
                        Log.Write("游戏切出前台 [" + hit.Name + "]（连续 " + _gameBlurTicks + " 次）→ 回退");
                        RevertSnapshot("切出游戏窗口 [" + hit.Name + "]", false);
                        RefreshGameList();
                    }
                }
                else
                {
                    _gameBlurTicks = 0;
                    if (_gamePaused)
                    {
                        _gamePaused = false;
                        // 回到前台要重新套用，但必须先重新核对「仅当设备」：
                        // 实测踩过——游戏在后台时用户把设备切走了，这条恢复路径以前不看条件，
                        // 直接在耳机上套了 CS2 配置，两秒后才被下面那段纠正，中间是半套用状态。
                        if (!GameDeviceMatches(hit))
                        {
                            _activeGame = null;
                            _gamePaused = false;
                            Log.Write("游戏回到前台 [" + hit.Name + "] → 但当前设备不是「" + hit.OnlyDevice +
                                      "」（现在「" + EffectiveOutputName() + "」）→ 不套用");
                            RefreshGameList();
                            return;
                        }
                        Log.Write("游戏回到前台 [" + hit.Name + "] → 重新套用");
                        ApplyGameProfile(hit, false);
                        RefreshGameList();
                    }
                }
            }
            else if (_gamePaused)
            {
                // 这个游戏没开"切出即回退"，就按运行状态来
                _gamePaused = false;
                ApplyGameProfile(hit, _gameSnapshot == null);
                RefreshGameList();
            }
        }

        private static bool IsForegroundAmong(string processNameNoExt)
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return false;
                uint fg;
                GetWindowThreadProcessId(h, out fg);
                if (fg == 0) return false;
                foreach (var p in Process.GetProcessesByName(processNameNoExt))
                {
                    try { if ((uint)p.Id == fg) return true; } catch { }
                }
                return false;
            }
            catch { return false; }
        }

        private void KeepDefaultSane()
        {
            try
            {
                string cur = AudioEndpoints.GetDefaultName(EDataFlow.eRender);
                if (string.IsNullOrEmpty(cur) || cur.IndexOf("Audio Enhancer", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    _saneTicks = 0;                          // 默认没停在增强器上，什么都不用做
                    return;
                }

                // 刚对 FxSound 动过手（8 秒内）先别插嘴：
                // 它的配置文件有约 3 秒延迟，这期间读到"关着"可能是旧的，
                // 乱纠偏会把默认设备从它手里拽走，声音就会一顿一顿的
                if ((DateTime.UtcNow - FxSound.LastActionUtc).TotalSeconds < 8) { _saneTicks = 0; return; }
                if (FxSound.SuppressSpawn) { _saneTicks = 0; return; }

                bool running;
                try { running = FxSound.IsRunning(); } catch { running = true; }

                // 只要 FxSound 进程活着，就完全不碰默认设备：
                // 它自己管设备，我们插手只会造成"来回抢"——声音会断断续续。
                // 我们只处理"FxSound 已经退出、默认设备还卡在它的虚拟设备上"这种明确坏掉的情况。
                if (running) { _saneTicks = 0; return; }

                bool powerOn = false;
                try { powerOn = (FxSound.ReadSettingValue("power") ?? "0").Trim() == "1"; } catch { }

                if (running && powerOn) { _fxGoneCorrected = false; _saneTicks = 0; return; }   // 开着在正常用，别去动它
                // FxSound 完全没在跑时，只纠一次（否则会跟系统死磕、刷日志）
                if (!running && _fxGoneCorrected) return;

                // 要连续 3 个 tick（约 6 秒）都确认"它确实占着默认设备且处于关闭"才动手，
                // 避免因为状态短暂不一致而来回抢（那就是"声音一顿一顿"的来源）
                _saneTicks++;
                if (_saneTicks < 3) return;

                string target = FxSound.ReadSettingValue("output_device_name");
                if (string.IsNullOrEmpty(target)) return;
                var ep = AudioEndpoints.FindByName(EDataFlow.eRender, target);
                if (ep == null) return;
                if (AudioEndpoints.SetDefault(ep.Id, true))
                {
                    if (!running) _fxGoneCorrected = true;
                    Log.Write((running ? "FxSound 处于关闭状态" : "FxSound 没在运行") +
                              "，默认设备被它占着 → 已拨回「" + ep.Name + "」");
                }
            }
            catch (Exception ex) { Log.Write("默认设备纠偏失败: " + ex.Message); }
        }

        private bool GameDeviceMatches(GameProfile g)
        {
            if (string.IsNullOrEmpty(g.OnlyDevice)) return true;
            string cur = EffectiveOutputName();
            if (string.IsNullOrEmpty(cur)) return true;   // 读不到就别拦
            // 名称可能带 "扬声器 (...)" 这类前缀差异，用"包含"宽松比较
            if (cur.IndexOf(g.OnlyDevice, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (g.OnlyDevice.IndexOf(cur, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>
        /// 用户手动按了切音频热键：让游戏跟随立刻放手（既不套用、也不回退）。
        /// 为什么要这样：CS2 的配置是「仅当花再生效」，用户按 ^F5 把设备切到耳机后，
        /// 下一个 2 秒 tick 会判定「设备不再是花再」→ 回退 → 把 FxSound 重新打开、
        /// 输出改回花再，直接把用户的切换覆盖掉。手动操作必须赢。
        /// </summary>
        private void NoteManualAudioSwitch()
        {
            if (_activeGame == null || _gameUserOverride) return;
            var g = _activeGame;
            _gameUserOverride = true;
            _gamePaused = false;
            _gameBlurTicks = 0;
            _gameAppliedDevice = "";
            _gameSnapshot = null;      // 丢掉快照：游戏结束时不能再拿它覆盖用户的选择
            Log.Write("用户手动切音频 → 暂停 [" + g.Name + "] 的自动跟随（本次游戏内不再自动套用/回退）");
            RefreshGameList();
        }

        private DateTime _lastGameToastUtc = DateTime.MinValue;
        private string _lastGameToastKey = "";

        private void ApplyGameProfile(GameProfile g, bool recapture = true)
        {
            try
            {
                if (recapture || _gameSnapshot == null) _gameSnapshot = CaptureGameState();
                Log.Write("游戏启动 [" + g.Name + "] → " + g.Summary() + " | 启动前: " + DescribeSnapshot(_gameSnapshot));

                string device = g.Device;
                if (string.IsNullOrEmpty(device)) device = EffectiveOutputName();
                // 还拿不到就用"仅当设备"那一列：那条配置本来就是为这台设备写的
                if (string.IsNullOrEmpty(device)) device = g.OnlyDevice;

                var item = new HotkeyItem
                {
                    Label = "游戏:" + g.Name,
                    Type = Kind.Audio,
                    Device = device,
                    Mic = g.Mic,
                    FxPreset = g.FxPreset,
                    FxPower = g.FxPower
                };
                if (!string.IsNullOrEmpty(g.FxPreset) && string.IsNullOrEmpty(g.FxPower)) item.FxPower = "on";
                if (string.IsNullOrEmpty(item.Device)) { Report("游戏 " + g.Name + " 的配置里没有可用的输出设备", true); return; }
                _gameAppliedDevice = device;
                RunItem(item);

                // 内置调音模式下：把目标设备的 EQ 换成这个游戏的预设（EAPO 会自动热载）
                ApplyGameTune(device, g.FxPreset);

                // 弹窗提示（焦点来回切时 3 秒内只提示一次，避免刷屏）
                string key = g.Name + "|" + device + "|" + g.FxPreset;
                if (key != _lastGameToastKey || (DateTime.UtcNow - _lastGameToastUtc).TotalSeconds > 3)
                {
                    _lastGameToastKey = key;
                    _lastGameToastUtc = DateTime.UtcNow;
                    string msg = "游戏 " + g.Name + " → " + device;
                    if (!string.IsNullOrEmpty(g.FxPreset))
                        msg += (IsBuiltinTune() ? " · EQ 预设 " + g.FxPreset : " · 预设 " + g.FxPreset);
                    Report(msg, false, 2200);
                }
            }
            catch (Exception ex) { Log.Write("套用游戏配置失败: " + ex.Message); }
        }

        /// <summary>
        /// 目标设备已经不在的时候，回退到哪台：优先 @fallbackOutput，其次自动挑一台还在的物理设备。
        /// 用户实测：拔掉 XIBERIA 耳机后，游戏回退还往它切 —— 结果整台机器一点声音都没有。
        /// </summary>
        private string ResolveFallbackOutput(string missing)
        {
            try
            {
                string fb = _settings.FallbackOutput;
                if (!string.IsNullOrEmpty(fb) && AudioEndpoints.OutputExists(fb)) return fb;
                string pick = PickPhysicalOutput();
                if (!string.IsNullOrEmpty(pick) &&
                    !string.Equals(pick, missing, StringComparison.OrdinalIgnoreCase) &&
                    AudioEndpoints.OutputExists(pick)) return pick;
                foreach (var e in AudioEndpoints.Outputs())
                {
                    if (string.Equals(e.Name, missing, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsVirtualName(e.Name)) continue;
                    return e.Name;
                }
            }
            catch { }
            return "";
        }

        private void RevertSnapshot(string reason, bool clearSnapshot)        {
            try
            {
                ClearGameTune();          // 不管有没有快照，游戏结束了就该把 EQ 换回来
                var snap = _gameSnapshot;
                if (snap == null) return;
                if (clearSnapshot) _gameSnapshot = null;
                Log.Write(reason + " → 恢复: " + DescribeSnapshot(snap));
                if (reason.IndexOf("游戏退出", StringComparison.Ordinal) >= 0)
                    Report(reason, false, 2200);

                string device = snap.FxOn ? snap.FxOutput : snap.SysDefault;
                if (string.IsNullOrEmpty(device)) device = snap.FxOutput;
                if (string.IsNullOrEmpty(device)) device = snap.SysDefault;
                if (string.IsNullOrEmpty(device)) device = EffectiveOutputName();

                // 快照里的设备可能已经拔掉了（用户实测：拔了 XIBERIA 耳机，回退还往那台切 → 全静音）。
                // 目标不存在就改切"兜底输出"（@fallbackOutput），没配就自动挑一台还在的物理设备。
                if (!string.IsNullOrEmpty(device) && !AudioEndpoints.OutputExists(device))
                {
                    string fb = ResolveFallbackOutput(device);
                    Log.Write("回退目标「" + device + "」已经不在设备列表里（拔掉了？）→ 改用「" +
                              (string.IsNullOrEmpty(fb) ? "(放弃回退)" : fb) + "」");
                    if (string.IsNullOrEmpty(fb)) { _gameSnapshot = null; return; }
                    device = fb;
                }
                if (string.IsNullOrEmpty(device)) return;

                var item = new HotkeyItem
                {
                    Label = "游戏回退",
                    Type = Kind.Audio,
                    Device = device,
                    Mic = snap.Mic ?? "",
                    FxPreset = snap.Preset ?? "",
                    FxPower = snap.FxOn ? "on" : "off"
                };
                RunItem(item);
            }
            catch (Exception ex) { Log.Write("回退失败: " + ex.Message); }
        }

        private GameStateSnapshot CaptureGameState()
        {
            var gameStateSnapshot = new GameStateSnapshot();
            try
            {
                // 必须拿实时状态：status.json / FxSound.settings 都可能滞后几秒。
                // 实测踩过：拿旧值把用户的 demo6 快照成了 Demo2，游戏一退就把预设改回 Demo2，
                // 用户听到的是"多了一层滤镜"（Demo2 的 Main0=102，正好是 demo6 的两倍）。
                var st = FxSound.GetStatus(_settings.FxExe, true);
                gameStateSnapshot.FxOn = st.Running && (st.Power ?? false);
                gameStateSnapshot.FxOutput = st.OutputDevice ?? "";
                gameStateSnapshot.Preset = st.CurrentPreset ?? "";
            }
            catch { }
            try { gameStateSnapshot.SysDefault = AudioEndpoints.GetDefaultName(EDataFlow.eRender); } catch { }
            try { gameStateSnapshot.Mic = AudioEndpoints.GetDefaultName(EDataFlow.eCapture); } catch { }
            return gameStateSnapshot;
        }

        private static string DescribeSnapshot(GameStateSnapshot s)
        {
            if (s == null) return "(无)";
            return "FxSound=" + (s.FxOn ? "开" : "关") +
                   " 预设=" + (string.IsNullOrEmpty(s.Preset) ? "-" : s.Preset) +
                   " FxSound输出=" + (string.IsNullOrEmpty(s.FxOutput) ? "-" : s.FxOutput) +
                   " 系统默认=" + (string.IsNullOrEmpty(s.SysDefault) ? "-" : s.SysDefault) +
                   " 麦克风=" + (string.IsNullOrEmpty(s.Mic) ? "-" : s.Mic);
        }

        // 缓存：EffectiveOutputName 里要查 FxSound 状态 + 枚举音频端点，
        // 而游戏计时器每 2 秒就问一次 —— 游戏里这等于每 2 秒往音频栈里戳一下，
        // 很可能就是"隔一会儿卡一下"的来源（2026-11-06 用户实测）。
        private string _effOutCache = "";
        private DateTime _effOutAt = DateTime.MinValue;

        private string EffectiveOutputName()
        {
            int cacheMs = _inGameMode ? 8000 : 1500;
            if ((DateTime.UtcNow - _effOutAt).TotalMilliseconds < cacheMs) return _effOutCache;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var st = FxSound.GetStatus(_settings.FxExe, false);
                if (st.Running && (st.Power ?? false) && !string.IsNullOrEmpty(st.OutputDevice))
                {
                    _effOutCache = st.OutputDevice;
                    _effOutAt = DateTime.UtcNow;
                    return _effOutCache;
                }
            }
            catch { }
            try
            {
                _effOutCache = AudioEndpoints.GetDefaultName(EDataFlow.eRender) ?? "";
                _effOutAt = DateTime.UtcNow;
            }
            catch { }
            if (sw.ElapsedMilliseconds > 40 && _inGameMode)
                Log.Write("游戏内音频查询 " + sw.ElapsedMilliseconds + "ms（这次可能是一次卡顿）");
            return _effOutCache;
        }

        private class GameStateSnapshot
        {
            public bool FxOn;
            public string FxOutput = "";
            public string Preset = "";
            public string SysDefault = "";
            public string Mic = "";
        }
    }
}
