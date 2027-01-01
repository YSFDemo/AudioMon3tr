using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3tr
{
    public partial class MainForm : Form
    {
        // ---------------- 内置调音（仿 FxSound：5 项效果 + 主音量/均衡/Q/平衡 + 可变波段 EQ） ----------------
        private List<TunePreset> _tunePresets = new List<TunePreset>();
        private ListBox _tuneList;
        private Panel _eqScroll;
        private TableLayoutPanel _eqGrid;
        private readonly List<TrackBar> _eqSliders = new List<TrackBar>();
        private readonly List<Label> _eqVals = new List<Label>();
        private TaskbarWidget _tbWidget;
        private LitePanel _lite;
        private LyricsWidget _lyrics;
        private WheelHook _wheel;
        private ComboBox _cboDevice;
        private Label _lblDevChain;
        private Button _btnUse;
        private TableLayoutPanel _chainBar;
        private Button[] _chainButtons;
        private Label _lblChainHint;
        private Label _tuneStatus;
        private Label _tuneActive;
        private Timer _tuneLiveTimer;      // 拖滑杆防抖：停手 500ms 后写参数文件
        private string _tuneLiveReason = "";

        /// <summary>面板改动后延迟写参数文件（只在用 FxSound DSP 时）。</summary>
        private void ScheduleFxDspRefresh(string reason)
        {
            if (!_settings.FxDsp) return;
            _tuneLiveReason = reason;
            if (_tuneLiveTimer == null)
            {
                _tuneLiveTimer = new Timer { Interval = 500 };
                _tuneLiveTimer.Tick += (s2, e2) =>
                {
                    _tuneLiveTimer.Stop();
                    var cur = CurrentTunePreset();
                    if (cur == null) return;
                    // 只有"当前正在用的那个预设"改动才立刻生效，其它等用户点保存/应用
                    var active = PickActivePreset(Tuning.BuildDeviceMap(_items, _tunePresets, out var _m1, out var _n1));
                    if (active != null && !string.Equals(active.Name, cur.Name, StringComparison.OrdinalIgnoreCase)) return;
                    RefreshFxDspParams(cur, _tuneLiveReason);
                };
            }
            _tuneLiveTimer.Stop();
            _tuneLiveTimer.Start();
        }
        private ComboBox _cboBands;
        private Button _btnEapo;
        private bool _tuneLoading;
        private bool _syncingChain;    // 防止勾选框互相触发死循环

        /// <summary>FxSound 官方 DSP 插件路径（空=没装）。</summary>
        private string FxDspDllPath
        {
            get
            {
                if (!string.IsNullOrEmpty(_settings.FxDspDll) && File.Exists(_settings.FxDspDll))
                    return _settings.FxDspDll;
                string d = EqualizerApo.LocateConfigDir();
                if (!string.IsNullOrEmpty(d))
                {
                    // VSTPlugins 在 config 的上一级
                    string p2 = Path.Combine(Path.GetDirectoryName(d), "VSTPlugins", "fxdsp_vst.dll");
                    if (File.Exists(p2)) return p2;
                }
                return "";
            }
        }

        private string FxDspParamsPath
        {
            get
            {
                if (!string.IsNullOrEmpty(_settings.FxDspParams))
                {
                    try { Directory.CreateDirectory(Path.GetDirectoryName(_settings.FxDspParams)); } catch { }
                    return _settings.FxDspParams;
                }
                // 不能放 Program Files：程序平时不是管理员，写不进去；
                // 而 audiodg 是 LocalService，读 C:/Users/Public 没问题。两边都能访问的只有这里。
                string def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                          "AudioMon3tr", "fxdsp-params.txt");
                try { Directory.CreateDirectory(Path.GetDirectoryName(def)); } catch { }
                return def;
            }
        }
        private string _lastPhysicalOutput = "";
        // 游戏临时覆盖：打某个游戏时把某台设备的 EQ 换成游戏预设，退出后恢复
        private string _tuneAppliedDevice = null;   // 最近一次手动应用的设备
        private string _tuneAppliedPreset = null;   // 最近一次手动应用的预设（优先于映射里的第一个）
        private string _tuneGameDevice = null;
        private string _tuneGamePreset = null;

        private TrackBar _sMain, _sBass, _sClarity, _sSurround, _sAmbience, _sDynamic, _sLevel, _sBalance, _sQ;
        private Label _vMain, _vBass, _vClarity, _vSurround, _vAmbience, _vDynamic, _vLevel, _vBalance, _vQ;

        // 四选一的全局调音链路
        private static readonly string[] ChainKeys   = { "fxsound", "apo", "freevst", "official" };
        private static readonly string[] ChainNames  = {
            "① 外部 FxSound（FxSound.exe）",
            "② 内置调音 · Equalizer APO 原生 EQ",
            "③ 免费 VST 近似（ReaComp 动态 + 限幅）",
            "④ 内置调音 · 官方 FxSound DSP（移植，推荐）"
        };

        /// <summary>把设置翻译成"四选一"的下标。</summary>
        private int CurrentChainIndex()
        {
            if (!string.Equals(_settings.TuneEngine, "builtin", StringComparison.OrdinalIgnoreCase)) return 0;
            if (_settings.FxDsp) return 3;
            if (_settings.FreeVst) return 2;
            return 1;
        }

        /// <summary>把"四选一"写回设置（三个老开关同步成一致状态，不会再互相矛盾）。</summary>
        private void SetChainIndex(int i)
        {
            switch (i)
            {
                case 0: _settings.TuneEngine = "fxsound"; _settings.FxDsp = false; _settings.FreeVst = false; break;
                case 2: _settings.TuneEngine = "builtin"; _settings.FxDsp = false; _settings.FreeVst = true;  break;
                case 3: _settings.TuneEngine = "builtin"; _settings.FxDsp = true;  _settings.FreeVst = false; break;
                default: _settings.TuneEngine = "builtin"; _settings.FxDsp = false; _settings.FreeVst = false; break;
            }
        }

        /// <summary>把热键项里的音频设备列进"调音设备"下拉（去重，保持顺序）。</summary>
        private void ReloadTuneDevices()
        {
            if (_cboDevice == null) return;
            string keep = _cboDevice.SelectedItem as string;
            if (string.IsNullOrEmpty(keep)) keep = TuneTargetDevice();

            _syncingChain = true;
            try
            {
                _cboDevice.Items.Clear();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var it in _items)
                {
                    if (it.Type != Kind.Audio || string.IsNullOrEmpty(it.Device)) continue;
                    if (IsVirtualName(it.Device)) continue;
                    if (!seen.Add(it.Device)) continue;
                    _cboDevice.Items.Add(it.Device);
                }
                if (_cboDevice.Items.Count == 0) return;
                int idx = 0;
                for (int i = 0; i < _cboDevice.Items.Count; i++)
                    if (string.Equals((string)_cboDevice.Items[i], keep, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                _cboDevice.SelectedIndex = idx;
            }
            finally { _syncingChain = false; }
            OnTuneDeviceChanged();
        }

        /// <summary>当前在调音页选中的设备。</summary>
        private string TuneSelectedDevice()
        {
            if (_cboDevice != null && _cboDevice.SelectedItem is string s2 && !string.IsNullOrEmpty(s2)) return s2;
            return TuneTargetDevice();
        }

        /// <summary>换了设备：更新按钮文案 + 这台设备的链路提示。</summary>
        private void OnTuneDeviceChanged()
        {
            string dev = TuneSelectedDevice();
            if (_btnUse != null) _btnUse.Text = "把选中预设用到这台设备";
            if (_lblDevChain != null)
            {
                // 这台设备在热键项里的链路（跟随全局还是单独指定）
                HotkeyItem hit = null;
                foreach (var it in _items)
                {
                    if (it.Type != Kind.Audio) continue;
                    if (string.Equals(it.Device, dev, StringComparison.OrdinalIgnoreCase)) { hit = it; break; }
                }
                string over = hit == null || string.IsNullOrEmpty(hit.TuneChain) ? "跟随全局" : ("单独指定：" + ChainDisplay(hit));
                string preset = hit == null || string.IsNullOrEmpty(hit.FxPreset) ? "（未设预设）" : ("预设 " + hit.FxPreset);
                _lblDevChain.Text = "设备「" + dev + "」 → " + over + " ｜ " + preset;
            }
        }

        /// <summary>打开/关闭任务栏媒体控件（对标 FluentFlyout 的 TaskbarWindow）。</summary>
        internal void ToggleTaskbarWidget(bool show)
        {
            try
            {
                if (show && _settings.TbSource == 1)
                {
                    // 外部 FluentFlyout 模式：不显示我们的，改为把它拉起来
                    if (_tbWidget != null && !_tbWidget.IsDisposed) { _tbWidget.StopPolling(); _tbWidget.Hide(); }
                    // 注意：FluentFlyout 已在自己跑时再启动一次，它会通过命名事件让"已有实例"弹设置页。
                    // 所以这里只做"确保有一份在跑"，绝不重复拉起；要设置请点「打开 FluentFlyout 设置」。
                    EnsureSingleFluent();
                    _settings.TaskbarWidget = true;
                    try { Config.Save(_configPath, _items, _settings); } catch { }
                    try { SyncWidgetCheckboxes(); } catch { }
                    Log.Write("任务栏媒体控件: 外部 FluentFlyout 模式");
                    return;
                }

                if (show && _settings.TbSource == 2)
                {
                    // WPF 内嵌模式：自绘的那条只当"媒体数据源"用（不显示），界面交给 WPF 小组件
                    if (_tbWidget == null || _tbWidget.IsDisposed)
                    {
                        _tbWidget = new TaskbarWidget();
                        if (_wheel == null)
                            _wheel = new WheelHook(delta =>
                            {
                                var wfW = WpfWidgetHostForm.Active;
                                if (wfW != null && wfW.CursorInside()) return wfW.HandleWheel(delta);
                                if (_lyrics != null && !_lyrics.IsDisposed && _lyrics.Visible && _lyrics.CursorInside())
                                    return _lyrics.HandleWheel(delta);
                                return false;
                            });
                    }
                    ApplyTaskbarWidgetOptions();
                    _tbWidget.StopPolling();
                    _tbWidget.StartPolling();
                    var wf = WpfWidgetHostForm.Instance;
                    WpfWidgetHostForm.FeedEnabled = true;
                    WpfWidgetHostForm.GlobalActionHandler = key =>
                    {
                        if (key == "playpause") _ = MediaProbe.TryTogglePlayPauseAsync();
                        else if (key == "next") _ = MediaProbe.TryNextAsync();
                        else if (key == "prev") _ = MediaProbe.TryPrevAsync();
                    };
                    wf.PlaceAboveTaskbar();
                    wf.Show();
                    _settings.TaskbarWidget = true;
                    try { Config.Save(_configPath, _items, _settings); } catch { }
                    try { SyncWidgetCheckboxes(); } catch { }
                    Log.Write("任务栏媒体控件: 开（内置·WPF 小组件）");
                    return;
                }

                if (show)
                {
                    if (_tbWidget == null || _tbWidget.IsDisposed)
                    {
                        _tbWidget = new TaskbarWidget();
                        if (_wheel == null)
                            _wheel = new WheelHook(delta =>
                            {
                                if (_tbWidget != null && !_tbWidget.IsDisposed && _tbWidget.Visible && _tbWidget.CursorInside())
                                    return _tbWidget.HandleWheel(delta);
                                if (_lyrics != null && !_lyrics.IsDisposed && _lyrics.Visible && _lyrics.CursorInside())
                                    return _lyrics.HandleWheel(delta);
                                return false;
                            });
                        ApplyTaskbarWidgetOptions();
                        _tbWidget.Show();
                        _tbWidget.StartPolling();
                    }
                    ApplyTaskbarWidgetOptions();
                    _tbWidget.Show();
                    _tbWidget.StartPolling();
                    _settings.TaskbarWidget = true;
                }
                else
                {
                    if (_tbWidget != null && !_tbWidget.IsDisposed) { _tbWidget.StopPolling(); _tbWidget.Hide(); }
                    WpfWidgetHostForm.FeedEnabled = false;
                    var wf = WpfWidgetHostForm.Active;
                    if (wf != null && !wf.IsDisposed) { try { wf.Hide(); } catch { } }
                    _settings.TaskbarWidget = false;
                }
                try { Config.Save(_configPath, _items, _settings); } catch { }
                try { SyncWidgetCheckboxes(); } catch { }
                Log.Write("任务栏媒体控件: " + (_settings.TaskbarWidget ? "开" : "关"));
            }
            catch (Exception ex)
            {
                Log.Write("任务栏控件异常: " + ex);
                Report("任务栏控件: " + ex.Message, true);
            }
        }

        /// <summary>
        /// 自动找 FluentFlyout.exe。
        /// 顺序很重要：**先找安装目录下自带的**（安装包会把整个 FluentFlyout 放进去），
        /// 再找常见安装位置，最后才是作者机那个 F:\任务栏切歌。
        /// 以前的顺序把作者机路径放在第一位，装到别人电脑上就会"文件缺失"。
        /// </summary>
        internal string FindFluentExe()
        {
            try
            {
                if (!string.IsNullOrEmpty(_settings.FluentExe) && System.IO.File.Exists(_settings.FluentExe))
                    return _settings.FluentExe;

                string appDir = System.IO.Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath);
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                foreach (string p in new[] {
                    System.IO.Path.Combine(appDir, @"FluentFlyout\FluentFlyout.exe"),                       // 安装包自带（首选）
                    System.IO.Path.Combine(appDir, "FluentFlyout", "FluentFlyout.exe"),
                    System.IO.Path.Combine(local, @"Programs\AudioMon3tr\FluentFlyout\FluentFlyout.exe"),
                    System.IO.Path.Combine(local, @"Programs\AudioMon3tr\FluentFlyout\FluentFlyout.exe"),
                    System.IO.Path.Combine(local, @"Programs\FluentFlyout\FluentFlyout.exe"),
                    System.IO.Path.Combine(pf, @"FluentFlyout\FluentFlyout.exe"),
                    @"F:\任务栏切歌\FluentFlyout.exe"                                                       // 作者机（最后）
                })
                    if (System.IO.File.Exists(p)) { _settings.FluentExe = p; return p; }
            }
            catch { }
            return "";
        }

        /// <summary>打开 FluentFlyout 的设置窗口（直接拉它的主程序）。</summary>
        internal void OpenFluentFlyoutSettings()
        {
            try
            {
                string exe = FindFluentExe();
                if (string.IsNullOrEmpty(exe)) { Report("没找到 FluentFlyout.exe，请先在它自己的设置里打开一次，或把路径填进配置 @fluentExe", true, 5000); return; }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
                Log.Write("已启动 FluentFlyout: " + exe);
            }
            catch (Exception ex) { Report("启动 FluentFlyout 失败: " + ex.Message, true); }
        }

        /// <summary>把 @tb* 设置灌进任务栏控件（照抄 FluentFlyout 的 TaskbarWidget* 选项）。</summary>
        internal void ApplyTaskbarWidgetOptions()
        {
            if (_tbWidget == null || _tbWidget.IsDisposed) return;
            _tbWidget.PositionMode = _settings.TbPos;
            _tbWidget.OnTaskbar = _settings.TbOnTaskbar;
            _tbWidget.FixedWidth = _settings.TbFixedWidth;
            _tbWidget.BarWidth = _settings.TbWidth;
            _tbWidget.ShowControls = _settings.TbControls;
            _tbWidget.ShowVisualizer = _settings.TbVisualizer;
            _tbWidget.ScrollTitle = _settings.TbScrolling;
            _tbWidget.HideWhenIdle = _settings.TbHideWhenIdle;
            _tbWidget.Blur = _settings.TbBlur;
            _tbWidget.OpacityPercent = Math.Max(10, Math.Min(100, _settings.TbOpacity));
            _tbWidget.OffsetX = _settings.TbOffsetX;
            _tbWidget.WaveWidth = _settings.TbWaveWidth;
            _tbWidget.ControlsRight = _settings.TbControlsRight;
            _tbWidget.PauseOverlay = _settings.TbPauseOverlay;
            _tbWidget.ApplyOptions();
        }

        /// <summary>打开/关闭 FxSound 风格迷你面板（预设 + 设备 + 滚轮调音量）。</summary>
        internal void ToggleLitePanel(bool show)
        {
            try
            {
                if (show)
                {
                    if (_lite == null || _lite.IsDisposed)
                    {
                        _lite = new LitePanel();
                        _lite.PresetChosen += name => ApplyPresetToCurrentDevice(name);
                        _lite.DeviceChosen += name =>
                        {
                            Task.Run(() =>
                            {
                                bool ok = AudioEndpoints.SetDefaultByNameRetry(EDataFlow.eRender, name, true, 4, 250);
                                Ui(() =>
                                {
                                    Log.Write("迷你面板切设备 [" + name + "]: " + (ok ? "成功" : "失败"));
                                    RefreshLitePanel();
                                });
                            });
                        };
                        _lite.DockBottomLeft();
                    }
                    _lite.Show();
                    RefreshLitePanel();
                    _settings.LitePanel = true;
                }
                else
                {
                    if (_lite != null && !_lite.IsDisposed) _lite.Hide();
                    _settings.LitePanel = false;
                }
                try { Config.Save(_configPath, _items, _settings); } catch { }
                Log.Write("FxSound 迷你面板: " + (_settings.LitePanel ? "开" : "关"));
            }
            catch (Exception ex) { Log.Write("迷你面板异常: " + ex.Message); Report("迷你面板: " + ex.Message, true); }
        }

        /// <summary>刷新迷你面板内容（预设 / 设备 / 当前状态）。</summary>
        internal void RefreshLitePanel()
        {
            if (_lite == null || _lite.IsDisposed) return;
            try
            {
                var names = new List<string>();
                foreach (var p in _tunePresets) names.Add(p.Name);
                var devs = new List<string>();
                try
                {
                    foreach (var e in AudioEndpoints.List(EDataFlow.eRender))
                        if (!string.IsNullOrEmpty(e.Name) && e.Name.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) < 0)
                            devs.Add(e.Name);
                }
                catch { }
                string curPreset = _tuneAppliedPreset;
                if (string.IsNullOrEmpty(curPreset))
                {
                    var cur = CurrentTunePreset();
                    if (cur != null) curPreset = cur.Name;
                }
                string curDev = "";
                try { curDev = AudioEndpoints.GetDefaultName(EDataFlow.eRender); } catch { }
                _lite.Fill(names, curPreset, devs, curDev, "链路: " + GlobalChainName());
            }
            catch (Exception ex) { Log.Write("刷新迷你面板失败: " + ex.Message); }
        }

        /// <summary>把某个预设套到当前默认设备上（迷你面板点预设时用）。</summary>
        internal void ApplyPresetToCurrentDevice(string presetName)
        {
            try
            {
                var p = _tunePresets.Find(x => string.Equals(x.Name, presetName, StringComparison.OrdinalIgnoreCase));
                if (p == null) { Report("找不到预设「" + presetName + "」", true); return; }
                RefreshFxDspParams(p, "迷你面板选预设");
                _tuneAppliedPreset = p.Name;
                try { _tuneAppliedDevice = AudioEndpoints.GetDefaultName(EDataFlow.eRender); } catch { }
                // 同时记到"当前设备对应的热键项"，切设备也能带上
                string dev = TuneSelectedDevice();
                foreach (var it in _items)
                {
                    if (it.Type != Kind.Audio || string.IsNullOrEmpty(it.Device)) continue;
                    if (!string.Equals(it.Device, dev, StringComparison.OrdinalIgnoreCase)) continue;
                    it.FxPreset = p.Name;
                    try { Config.Save(_configPath, _items, _settings); } catch { }
                    break;
                }
                Report("调音预设 → " + p.Name, false, 1800);
                RefreshLitePanel();
            }
            catch (Exception ex) { Log.Write("套用预设失败: " + ex.Message); }
        }

        /// <summary>打开/关闭任务栏歌词条（滚轮调音量）。DLC 页的开关调这个。</summary>
        internal void ToggleLyricsWidget(bool show)
        {
            try
            {
                if (show)
                {
                    if (_lyrics == null || _lyrics.IsDisposed)
                    {
                        _lyrics = new LyricsWidget();
                        _lyrics.Moved += (x, y) =>
                        {
                            _settings.LyricsX = x; _settings.LyricsY = y;
                            try { Config.Save(_configPath, _items, _settings); } catch { }
                        };
                        if (_settings.LyricsX >= 0 && _settings.LyricsY >= 0)
                            _lyrics.Location = new System.Drawing.Point(_settings.LyricsX, _settings.LyricsY);
                        else
                            _lyrics.DockBottomRight();

                        if (_wheel == null)
                            _wheel = new WheelHook(delta =>
                            {
                                if (_lyrics == null || _lyrics.IsDisposed || !_lyrics.Visible) return false;
                                if (!_lyrics.CursorInside()) return false;
                                return _lyrics.HandleWheel(delta);
                            });
                        _lyrics.Show();
                        _lyrics.StartPolling();
                    }
                    _lyrics.Show();
                    _settings.LyricsWidget = true;
                }
                else
                {
                    if (_lyrics != null && !_lyrics.IsDisposed) { _lyrics.StopPolling(); _lyrics.Hide(); }
                    _settings.LyricsWidget = false;
                }
                try { Config.Save(_configPath, _items, _settings); } catch { }
                Log.Write("任务栏歌词条: " + (_settings.LyricsWidget ? "开" : "关"));
            }
            catch (Exception ex) { Log.Write("歌词条异常: " + ex.Message); Report("歌词条: " + ex.Message, true); }
        }

        /// <summary>选中某条链路：写设置 + 存盘 + 重写配置 + 刷新界面。</summary>
        private void SelectChain(int idx, bool toast)
        {
            if (idx == 3 && string.IsNullOrEmpty(FxDspDllPath))
            {
                Report("没找到 fxdsp_vst.dll —— 先把官方 DSP 编出来（tools/fxsound-dsp/build-fxdsp.ps1），或先选别的链路", true, 4000);
                HighlightChain(CurrentChainIndex());
                return;
            }

            // 只做最快的事：写设置 + 记日志 + 高亮
            _syncingChain = true;
            try { SetChainIndex(idx); } finally { _syncingChain = false; }
            try { Config.Save(_configPath, _items, _settings); } catch { }
            Log.Write("调音链路 → " + ChainKeys[idx]);
            HighlightChain(idx);
            if (toast) Report("正在切换到 " + ChainNames[idx].Substring(2) + " …", false, 1500);

            // 重活全部丢到后台：
            //  · 结束 FxSound、恢复默认设备（可能 spawn 子进程，一次几秒）
            //  · 同步 FxSound 自启（注册表/文件）
            //  · 重写 EAPO 配置 + DSP 参数
            // 这些东西在 UI 线程上跑会把鼠标都卡住。
            int chainIdx = idx;
            bool wantToast = toast;
            Task.Run(() =>
            {
                string err = null;
                try
                {
                    if (chainIdx == 3) EnsureFxNotRunningForBuiltin(false);

                    // ① 外部 FxSound 链路：以前这里只把"开机自启"打开，程序本身不会起来，
                    // 用户选了链路却发现 FxSound 没开（2026-11-16 提问）。现在直接拉起来。
                    if (chainIdx == 0)
                    {
                        try
                        {
                            if (!FxSound.IsRunning())
                            {
                                string fxExe = FxSound.LocateExe(_settings.FxExe);
                                if (!string.IsNullOrEmpty(fxExe) && FxSound.Start(fxExe, true))
                                    Log.Write("调音链路 ①: 已启动 FxSound（" + fxExe + "）");
                                else
                                    Log.Write("调音链路 ①: 启动 FxSound 失败（找不到或启动被拒）");
                            }
                        }
                        catch (Exception ex) { Log.Write("调音链路 ①: 启动 FxSound 异常 " + ex.Message); }
                    }

                    try
                    {
                        bool wantFxStart = (chainIdx == 0);
                        if (_settings.FxAutoStart != wantFxStart)
                        {
                            _settings.FxAutoStart = wantFxStart;
                            FxSound.SetAutoStart(wantFxStart);
                            try { Config.Save(_configPath, _items, _settings); } catch { }
                            Log.Write("FxSound 开机自启 → " + (wantFxStart ? "开" : "关"));
                        }
                    }
                    catch (Exception ex) { Log.Write("同步 FxSound 自启失败: " + ex.Message); }

                    if (!string.IsNullOrEmpty(_tuneGameDevice))
                    {
                        Log.Write("切换链路 → 清除游戏覆盖 [" + _tuneGameDevice + " → " + _tuneGamePreset + "]");
                        ClearGameTune();
                    }

                    List<string> miss;
                    err = WriteTuneConfig(out miss);
                }
                catch (Exception ex) { err = "切换链路异常: " + ex.Message; }

                Ui(() =>
                {
                    try { RefreshChainUi(); RefreshTuneStatus(); } catch { }
                    if (wantToast) Report(err ?? ("调音链路: " + ChainNames[chainIdx].Substring(2)), err != null, 2600);
                });
            });
        }

        /// <summary>按钮高亮（选中=深色+白字，未选中=普通）。</summary>
        private void HighlightChain(int idx)
        {
            if (_chainButtons == null) return;
            for (int i = 0; i < _chainButtons.Length; i++)
            {
                var b = _chainButtons[i];
                if (b == null) continue;
                bool on = (i == idx);
                b.Tag = on ? AppleTheme.TagPrimary : AppleTheme.TagSecondary;
                b.BackColor = on ? AppleTheme.Accent : AppleTheme.Fill;
                b.ForeColor = on ? Color.White : AppleTheme.Text;
                b.Font = on ? AppleTheme.BodyStrong : AppleTheme.Body;
                b.Invalidate();
            }
        }

        private TabPage BuildTuningTab()
        {
            var page = new TabPage("调音") { Padding = new Padding(3) };
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 114));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 176));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

            // ---------- 顶部：链路四选一 + 两个动作 + 状态 ----------
            var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4 };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168));
            top.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            top.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            top.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            top.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));

            var lblDev = new Label { Text = "调音设备", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            top.Controls.Add(lblDev, 0, 0);

            _cboDevice = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 3, 6, 3) };
            _cboDevice.SelectedIndexChanged += (s2, e2) => OnTuneDeviceChanged();
            top.Controls.Add(_cboDevice, 1, 0);
            top.SetColumnSpan(_cboDevice, 2);

            // 四选一：平铺按钮（选中的高亮），点一下立刻切换并写入
            _chainBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = new Padding(0, 2, 4, 2) };
            for (int bi = 0; bi < 4; bi++) _chainBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            _chainButtons = new Button[4];
            string[] shortNames = { "① 外部 FxSound", "② 内置 APO 原生", "③ 免费 VST", "④ 官方 DSP（移植）" };
            for (int bi = 0; bi < 4; bi++)
            {
                int idx2 = bi;
                var b = new Button
                {
                    Text = shortNames[bi],
                    Dock = DockStyle.Fill,
                    FlatStyle = FlatStyle.Flat,
                    Margin = new Padding(0, 0, 4, 0),
                    TextAlign = ContentAlignment.MiddleCenter
                };
                b.Click += (s2, e2) => SelectChain(idx2, true);
                _chainButtons[bi] = b;
                _chainBar.Controls.Add(b, bi, 0);
            }
            top.Controls.Add(_chainBar, 1, 1);
            top.SetColumnSpan(_chainBar, 1);
            _lblDevChain = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.DimGray, Text = "" };
            top.Controls.Add(_lblDevChain, 0, 2);
            top.SetColumnSpan(_lblDevChain, 2);

            var btnApply = new Button { Text = "写入配置", Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
            btnApply.Click += (s, e) => ApplyTuneToEapo(true);
            top.Controls.Add(btnApply, 2, 1);

            var btnUse = new Button { Text = "把选中预设用到花再", Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
            btnUse.Click += (s, e) => ApplySelectedToDevice();
            top.Controls.Add(btnUse, 2, 2);
            _btnUse = btnUse;

            var row2 = new Panel { Dock = DockStyle.Fill };
            _tuneStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "" };
            row2.Controls.Add(_tuneStatus);
            top.Controls.Add(row2, 0, 3);
            top.SetColumnSpan(row2, 3);

            _lblChainHint = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "",
                ForeColor = Color.DimGray
            };
            _lblChainHint.Visible = false;
            root.Controls.Add(top, 0, 0);

            // ---------- 效果区（右侧标注哪些只在官方 DSP 生效）----------
            var eff = new AppleGroupBox { Dock = DockStyle.Fill, Padding = new Padding(10, 26, 10, 8), Text = "效果（标 ★ 的三项只有官方 DSP 链路能真正生效）" };
            var effGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 5 };
            effGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
            effGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            effGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            effGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
            effGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            effGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            for (int i = 0; i < 5; i++) effGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 20));

            _sMain = AddSlider(effGrid, 0, 0, "主音量", -12, 12, 3, " dB", 1, out _vMain, p => p.MainVol, (p, v) => p.MainVol = v);
            _sBass = AddSlider(effGrid, 0, 3, "低音增强", -12, 12, 3, " dB", 1, out _vBass, p => p.Bass, (p, v) => p.Bass = v);
            _sClarity = AddSlider(effGrid, 1, 0, "清晰度", -12, 12, 3, " dB", 1, out _vClarity, p => p.Clarity, (p, v) => p.Clarity = v);
            _sSurround = AddSlider(effGrid, 1, 3, "环绕声", 0, 100, 20, "", 1, out _vSurround, p => p.Surround, (p, v) => p.Surround = v);
            _sAmbience = AddSlider(effGrid, 2, 0, "★ 环境", 0, 100, 20, "", 1, out _vAmbience, p => p.Ambience, (p, v) => p.Ambience = v);
            _sDynamic = AddSlider(effGrid, 2, 3, "★ 动态增强", 0, 100, 20, "", 1, out _vDynamic, p => p.Dynamic, (p, v) => p.Dynamic = v);
            _sLevel = AddSlider(effGrid, 3, 0, "★ 音量均衡", 0, 12, 3, " dB", 1, out _vLevel, p => p.VolumeLevel, (p, v) => p.VolumeLevel = v);
            _sBalance = AddSlider(effGrid, 3, 3, "声道平衡", -100, 100, 50, "", 100, out _vBalance, p => p.Balance, (p, v) => p.Balance = v);
            _sQ = AddSlider(effGrid, 4, 0, "滤波器Q", 3, 30, 5, "x", 10, out _vQ, p => p.Q, (p, v) => p.Q = v);
            eff.Controls.Add(effGrid);
            root.Controls.Add(eff, 0, 1);

            // ---------- 中间：左预设 / 右 EQ ----------
            var mid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            mid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 236));
            mid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            _tuneList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            _tuneList.SelectedIndexChanged += (s, e) => { if (!_tuneLoading) ShowTunePreset(_tuneList.SelectedIndex); };
            left.Controls.Add(_tuneList, 0, 0);

            var bandRow = new Panel { Dock = DockStyle.Fill };
            var lblBand = new Label { Text = "波段数", Dock = DockStyle.Left, Width = 58, TextAlign = ContentAlignment.MiddleLeft };
            _cboBands = new ComboBox { Dock = DockStyle.Left, Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboBands.Items.AddRange(new object[] { "10 波段", "15 波段 ISO", "31 波段 ISO" });
            _cboBands.SelectedIndexChanged += (s, e) =>
            {
                if (_tuneLoading) return;
                var p = CurrentTunePreset();
                if (p == null) return;
                int cnt = _cboBands.SelectedIndex == 1 ? 15 : (_cboBands.SelectedIndex == 2 ? 31 : 10);
                if (cnt == p.BandCount) return;
                p.RebuildBands(cnt);
                RebuildEqSliders();
            };
            bandRow.Controls.Add(_cboBands);
            bandRow.Controls.Add(lblBand);
            left.Controls.Add(bandRow, 0, 1);

            var btns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            btns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            btns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            btns.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            btns.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            var bNew = new Button { Text = "新建", Dock = DockStyle.Fill };
            bNew.Click += (s, e) => NewTunePreset();
            var bDel = new Button { Text = "删除", Dock = DockStyle.Fill };
            bDel.Click += (s, e) => DeleteTunePreset();
            var bImp = new Button { Text = "从 FxSound 导入", Dock = DockStyle.Fill };
            bImp.Click += (s, e) => ImportTuneFromFac();
            var bSave = new Button { Text = "保存预设", Dock = DockStyle.Fill };
            bSave.Click += (s, e) => SaveTunePresets(true);
            btns.Controls.Add(bNew, 0, 0); btns.Controls.Add(bDel, 1, 0);
            btns.Controls.Add(bImp, 0, 1); btns.Controls.Add(bSave, 1, 1);
            left.Controls.Add(btns, 0, 2);
            mid.Controls.Add(left, 0, 0);

            _eqScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            _eqGrid = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, AutoSize = true };
            _eqGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
            _eqGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _eqGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62));
            _eqScroll.Controls.Add(_eqGrid);
            mid.Controls.Add(_eqScroll, 1, 0);
            root.Controls.Add(mid, 0, 2);

            _tuneActive = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "" };
            root.Controls.Add(_tuneActive, 0, 3);

            page.Controls.Add(root);
            LoadTunePresets();
            ReloadTuneDevices();
            RefreshTuneStatus();
            return page;
        }

        // ---------------- 通用滑杆构造 ----------------
        private TrackBar AddSlider(TableLayoutPanel grid, int row, int col, string text, int min, int max, int tick,
                                   string suffix, int scale,
                                   out Label valueLabel,
                                   Func<TunePreset, double> get, Action<TunePreset, double> set)
        {
            grid.Controls.Add(new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, col, row);
            var tb = new TrackBar
            {
                Dock = DockStyle.Fill,
                Minimum = min,
                Maximum = max,
                TickFrequency = Math.Max(1, tick),
                SmallChange = Math.Max(1, (max - min) / 24),
                LargeChange = Math.Max(1, (max - min) / 8)
            };
            // 注意：不能在初始化器里直接写 Value=0 —— 滤波器Q 的范围是 3~30，0 会抛异常
            tb.Value = Math.Max(tb.Minimum, Math.Min(tb.Maximum, 0));
            string fmt = scale >= 10 ? "0.0" : "0";
            var vl = new Label { Text = (0.0).ToString(fmt) + suffix, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            tb.ValueChanged += (s, e) =>
            {
                double v = tb.Value / (double)scale;
                vl.Text = v.ToString(fmt) + suffix;
                if (_tuneLoading) return;
                var p = CurrentTunePreset();
                if (p != null) { set(p, v); ScheduleFxDspRefresh("拖滑杆"); }
            };
            grid.Controls.Add(tb, col + 1, row);
            grid.Controls.Add(vl, col + 2, row);
            valueLabel = vl;
            return tb;
        }

        // ---------------- EQ 区（波段数可变） ----------------
        private void RebuildEqSliders()
        {
            var p = CurrentTunePreset();
            int cnt = p == null ? 10 : p.BandCount;
            var freqs = TunePreset.FreqsFor(cnt);

            _tuneLoading = true;
            try
            {
                _eqGrid.SuspendLayout();
                _eqGrid.Controls.Clear();
                _eqGrid.RowStyles.Clear();
                _eqGrid.RowCount = freqs.Length;
                for (int i = 0; i < freqs.Length; i++) _eqGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
                _eqSliders.Clear();
                _eqVals.Clear();

                for (int i = 0; i < freqs.Length; i++)
                {
                    double f = freqs[i];
                    string fl = f >= 1000 ? (f / 1000.0).ToString("0.#") + "k" : f.ToString("0.#");
                    _eqGrid.Controls.Add(new Label
                    {
                        Text = fl + " Hz",
                        Dock = DockStyle.Fill,
                        TextAlign = ContentAlignment.MiddleLeft
                    }, 0, i);

                    var tb = new TrackBar
                    {
                        Dock = DockStyle.Fill,
                        Minimum = -12,
                        Maximum = 12,
                        TickFrequency = 3,
                        SmallChange = 1,
                        LargeChange = 3
                    };
                    tb.Value = Math.Max(tb.Minimum, Math.Min(tb.Maximum, 0));
                    int idx = i;
                    tb.ValueChanged += (s, e) =>
                    {
                        if (idx < _eqVals.Count) _eqVals[idx].Text = tb.Value + " dB";
                        if (_tuneLoading) return;
                        var cur = CurrentTunePreset();
                        if (cur != null && idx < cur.Bands.Count) { cur.Bands[idx].Gain = tb.Value; ScheduleFxDspRefresh("拖EQ"); }
                    };
                    _eqSliders.Add(tb);
                    _eqGrid.Controls.Add(tb, 1, i);

                    var vl = new Label { Text = "0 dB", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
                    _eqVals.Add(vl);
                    _eqGrid.Controls.Add(vl, 2, i);
                }
                _eqGrid.ResumeLayout();
            }
            finally { _tuneLoading = false; }
            ShowTunePreset(_tuneList == null ? -1 : _tuneList.SelectedIndex);
        }

        // ---------------- 预设显示/读写 ----------------
        /// <summary>
        /// 内置调音模式的硬性前提：FxSound 不能运行。
        /// 它一旦运行就会把系统默认设备抢到自己的虚拟设备上，EQ 就挂在物理设备上永远轮不到，
        /// 而且"仅当设备"之类的判断也会对不上。
        /// 启动时和切到内置模式时都调用一次。
        /// </summary>
        private Timer _audioGuard;          // 内置模式的音频守护：FxSound 一冒头就清掉、默认设备被抢就抢回来
        private DateTime _lastGuardAction = DateTime.MinValue;
        private string _lastSeenRender = null;   // 上一次"看到"的默认输出，用来抓外部改动
        // 本进程"读不到默认设备"的诊断状态：限频写日志，别把日志刷成一片
        private bool _readFailNoted = false;
        private DateTime _readFailLoggedAt = DateTime.MinValue;
        private DateTime _slowReadLoggedAt = DateTime.MinValue;   // "读默认设备很慢"日志限频
        private int _lockReadFailStreak;    // 输出锁连续读空次数（UI 线程读法退避用）
        private int _lockTickNo;
        private int _guardReadFailStreak;   // 守护连续读空次数
        private int _guardTickNo;

        /// <summary>本进程读空默认设备时记一笔（同一次故障只在开头和每 10 分钟写一次日志）。</summary>
        private void NoteDefaultReadFail(string who, string err)
        {
            if (_readFailNoted && (DateTime.UtcNow - _readFailLoggedAt).TotalMinutes < 10) return;
            _readFailNoted = true;
            _readFailLoggedAt = DateTime.UtcNow;
            Log.Write(who + ": 本进程读不到默认设备（LastError=" + (string.IsNullOrEmpty(err) ? "空" : err) +
                      "，本次耗时=" + AudioEndpoints.LastReadMs + "ms），改用后台线程/子进程读" +
                      " 诊断{" + AudioEndpoints.DiagDefaultName(EDataFlow.eRender) + "}");
        }

        /// <summary>读一次默认输出名；耗时超过 100ms 就记一笔（限频 1 分钟），用于定位 UI 线程卡顿。</summary>
        private string ReadDefaultOutSlow(string who)
        {
            string n = AudioEndpoints.GetDefaultNameRetry(EDataFlow.eRender);
            if (AudioEndpoints.LastReadMs >= 100 && (DateTime.UtcNow - _slowReadLoggedAt).TotalSeconds >= 60)
            {
                _slowReadLoggedAt = DateTime.UtcNow;
                Log.Write(who + ": 读默认设备很慢 " + AudioEndpoints.LastReadMs + "ms（成功=" +
                          (string.IsNullOrEmpty(n) ? "否" : "是") + "）");
            }
            return n;
        }

        /// <summary>读回来了：如果之前记过故障，写一条"恢复正常"，便于事后判断这条链路健康度。</summary>
        private void NoteDefaultReadOk(string name)
        {
            if (!_readFailNoted) return;
            _readFailNoted = false;
            Log.Write("默认设备读取: 恢复正常（读到「" + name + "」）");
        }

        /// <summary>启动音频守护（内置模式下每 15 秒巡检一次）。</summary>
        private void StartAudioGuard()
        {
            if (_audioGuard != null) return;
            _audioGuard = new Timer { Interval = 15000 };
            _audioGuard.Tick += (s2, e2) => { try { AudioGuardTick(); } catch (Exception ex) { Log.Write("音频守护异常: " + ex.Message); } };
            _audioGuard.Start();
            StartOutputLock();
            Log.Write("音频守护: 已启动（内置模式下每 15 秒检查 FxSound 与默认设备）");
        }

        // ---------------- 输出锁定 ----------------
        // 为什么需要：这台机器上 XIBERIA Audio Center（耳机自带的控制台，F:\xiboliyaS21max\CPL\）会在我们
        // 切完一两秒后把默认输出抢回「耳机扬声器 (XIBERIA S21 MAX)」。实测日志：
        //   20:50:47.660 子进程切换 成功: 扬声器 (花再 ...)（切换后=耳机扬声器 (XIBERIA S21 MAX)，结果: 成功）
        // 也就是说"切是切到了"，但马上被抢。光记日志没用，这里每 2 秒核对一次，被改走就抢回来。
        private Timer _outputLock;
        private DateTime _lastLockTry = DateTime.MinValue;
        private DateTime _lockWindowStart = DateTime.MinValue;
        private int _lockHits;
        private bool _lockMismatchArmed;                       // 上一拍已读到"不一致"，这一拍才核实
        private DateTime _lockPauseUntil = DateTime.MinValue;  // 抢太频繁后停手的截止时间
        private DateTime _lockPhantomLoggedAt = DateTime.MinValue;
        private int _lockEmpty;
        private bool _lockReported;
        private bool _inGameMode;

        /// <summary>
        /// 游戏在跑时把本程序的后台动作全部熄火（小组件 40ms 重绘 / 900ms 抢顶层 / 媒体轮询 /
        /// 2 秒输出锁定 / 切后 3 秒复核的子进程）。用户反馈独占全屏下"每隔几秒画面锁一下、
        /// 鼠标跳一下"，这些周期性动作是主要嫌疑，游戏里先彻底安静，退出游戏立刻恢复。
        /// </summary>
        private void SetGameMode(bool on)
        {
            if (_inGameMode == on) return;
            _inGameMode = on;
            try { if (_tbWidget != null && !_tbWidget.IsDisposed) _tbWidget.SetSuspended(on); } catch { }
            Log.Write(on
                ? "游戏模式: 暂停小组件 / 输出锁定 / 媒体轮询（退出游戏自动恢复）"
                : "游戏模式: 已恢复（小组件、输出锁定、媒体轮询重新上岗）");
        }

        private void StartOutputLock()
        {
            if (_outputLock != null) return;
            _outputLock = new Timer { Interval = 2000 };
            _outputLock.Tick += (s, e) =>
            {
                long t0 = Environment.TickCount64;
                try { OutputLockTick(); }
                catch { }
                finally
                {
                    long ms = Environment.TickCount64 - t0;
                    if (ms >= 80) Log.Write("输出锁一拍: " + ms + "ms（最近一次读默认设备 " + AudioEndpoints.LastReadMs + "ms）");
                }
            };
            _outputLock.Start();
        }

        // ---------------- UI 卡顿探针 ----------------
        // 一个 120ms 的 UI 线程定时器，量"两次 tick 之间隔了多久"。
        // 只要本程序的消息循环被谁占住，这个值就会明显偏大 —— 用它来判断"用户感觉的卡顿"到底是不是我们。
        private Timer _uiWatch;
        private long _uiLastTick;

        private void StartUiWatchdog()
        {
            if (_uiWatch != null) return;
            _uiLastTick = Environment.TickCount64;
            _uiWatch = new Timer { Interval = 120 };
            _uiWatch.Tick += (s, e) =>
            {
                long now = Environment.TickCount64;
                long gap = now - _uiLastTick;
                _uiLastTick = now;
                if (gap >= 180)
                    Log.Write("UI 卡顿 " + gap + "ms（本程序消息循环被占住 → 这次卡顿可能是我们的）");
            };
            _uiWatch.Start();
        }

        private void OutputLockTick()
        {
            // 规则：UI 线程上**只读**（枚举/读默认名，几毫秒），真正的切换（可能起子进程）全部丢后台。
            // 反过来的做法（读也放后台）实测更糟：线程池线程里 COM 没初始化好，枚举直接返回空，
            // 会把"设备明明在"判成"不在"（2026-11-04 23:40 踩过）。
            if (_lockBusy) return;
            if (!_settings.LockOutput) return;
            if (_inGameMode) return;                              // 打游戏时一律不守，别碰音频栈
            if (!IsBuiltinTune()) return;                         // 只有 ② 内置链路才守
            if (!string.IsNullOrEmpty(_tuneGameDevice)) return;   // 游戏覆盖期间别插手
            if ((DateTime.UtcNow - _lastLockTry).TotalSeconds < 4) return;

            string target = _lastPhysicalOutput;
            if (string.IsNullOrEmpty(target)) target = _settings.LastPhysicalOutput;
            if (string.IsNullOrEmpty(target)) return;

            // 先读"当前默认输出"（一次枚举，最便宜），一致就立刻返回 ——
            // 原来这里先做 OutputExists（又一次全量枚举），每 2 秒两次枚举，白花时间。
            // 本进程 COM 失效期间一次读要 60–95ms，2 秒一次就是白白吃掉 3–5% 的 UI 线程：
            // 连续读空就退避，每 8 拍（约 16 秒）才真读一次，其它拍直接用后台线程的读数。
            string cur = "";
            bool haveCache = AudioEndpoints.TryGetCachedRenderName(4000, out cur) && !string.IsNullOrEmpty(cur);
            bool doUiRead = !haveCache && (_lockReadFailStreak < 3 || (_lockTickNo++ % 8 == 0));
            if (!haveCache && doUiRead) cur = ReadDefaultOutSlow("输出锁定");
            if (string.IsNullOrEmpty(cur))
            {
                // UI 线程读空时的兜底：改用后台线程（MTA 初始化过）的读结果。
                // 以前这里直接 return —— 结果输出锁在最需要它的时候（本进程读不到）完全失效（2026-11-24 查明）。
                if (doUiRead)
                {
                    if (_lockReadFailStreak < int.MaxValue) _lockReadFailStreak++;
                    if (_lockReadFailStreak >= 3) NoteDefaultReadFail("输出锁定", AudioEndpoints.LastError);
                }
                if (AudioEndpoints.BackgroundDefaultNameAgeMs > 10000)
                    AudioEndpoints.RequestBackgroundDefaultName(EDataFlow.eRender);
                if (AudioEndpoints.BackgroundDefaultNameAgeMs <= 8000)
                    cur = AudioEndpoints.BackgroundDefaultName;
                if (string.IsNullOrEmpty(cur)) return;           // 真读不到才不乱动
            }
            else { _lockReadFailStreak = 0; NoteDefaultReadOk(cur); }
            if (string.Equals(cur, target, StringComparison.OrdinalIgnoreCase)) { _lockHits = 0; _lockMismatchArmed = false; return; }

            // ---- 防"陈旧读数"误抢（2026-12-12 断音事故）----
            // 长跑几个小时后本进程读到的默认设备名会变成 FxSound 虚拟设备，而真实默认根本没变。
            // 以前这里直接开抢，每 6 秒切一次设备，每次都重建音频流 → 浏览器/游戏声音间歇断。
            // 现在：① 连续两拍不一致才动；② 用子进程核实真实默认（子进程读的 ID/名字可靠）；
            //       ③ 真实 == 目标 → 判为读数陈旧，重置本进程缓存，不抢。
            if (!_lockMismatchArmed) { _lockMismatchArmed = true; return; }
            if (DateTime.UtcNow < _lockPauseUntil) return;
            if (AudioEndpoints.LastExternalDefaultNameAgeMs > 2000)
            {
                AudioEndpoints.RequestExternalDefaultName(EDataFlow.eRender, "输出锁定核实");
                return;                                   // 核实结果没回来，这一拍不动手
            }
            string realDefault = AudioEndpoints.LastExternalDefaultName ?? "";
            if (string.IsNullOrEmpty(realDefault)) return; // 无法核实 → 宁可漏守也不反复切
            if (string.Equals(realDefault, target, StringComparison.OrdinalIgnoreCase))
            {
                _lockMismatchArmed = false;
                _lockHits = 0;
                _lastSeenRender = target;
                AudioEndpoints.ResetForDiagnostics();
                if ((DateTime.UtcNow - _lockPhantomLoggedAt).TotalMinutes >= 5)
                {
                    _lockPhantomLoggedAt = DateTime.UtcNow;
                    try { Log.Write("输出锁定: 角色快照 " + AudioEndpoints.DiagDefaultName(EDataFlow.eRender)); } catch { }
                    Log.Write("输出锁定: 本进程读到「" + cur + "」但子进程核实真实默认是「" + realDefault +
                              "」→ 判为读数陈旧，不抢（已重置本进程音频缓存）");
                }
                return;
            }

            // 只有在"确实被改走了"的时候，才去确认目标设备还在不在（拔掉了就换兜底，只记一次）
            if (!AudioEndpoints.OutputExists(target))
            {
                if (!string.Equals(_lastMissingLogged, target, StringComparison.OrdinalIgnoreCase))
                {
                    _lastMissingLogged = target;
                    string fb = ResolveFallbackOutput(target);
                    Log.Write("输出锁定: 目标「" + target + "」不在设备列表里 → 改用「" +
                              (string.IsNullOrEmpty(fb) ? "(不守了)" : fb) + "」");
                    if (!string.IsNullOrEmpty(fb)) _lastPhysicalOutput = target = fb;
                }
                return;
            }
            _lastMissingLogged = null;

            if ((DateTime.UtcNow - _lockWindowStart).TotalMinutes > 2)
            {
                _lockWindowStart = DateTime.UtcNow;
                _lockHits = 0;
            }
            if (_lockHits >= 3)
            {
                // 真实被外部反复改走时，也别每 6 秒切一次：停 10 分钟，只记一条日志。
                _lockPauseUntil = DateTime.UtcNow.AddMinutes(10);
                _lockHits = 0;
                _lockWindowStart = DateTime.UtcNow;
                Log.Write("输出锁定: 2 分钟内已抢回 3 次（确实有别的软件在改默认输出）→ 停手 10 分钟，" +
                          "避免反复切设备打断声音；要彻底解决请关掉其它音频软件的自动切换");
                return;
            }

            _lastLockTry = DateTime.UtcNow;
            _lockHits++;
            _lockBusy = true;
            string tgt = target, prev = cur;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    bool ok = AudioEndpoints.SetByNameFast(EDataFlow.eRender, tgt, true);
                    _lastSeenRender = tgt;
                    _lockMismatchArmed = false;
                    if (ok) AudioEndpoints.InvalidateListCache();
                    Log.Write("输出锁定: 默认被改成「" + prev + "」，已抢回「" + tgt + "」" + (ok ? "" : "（这次没抢回来）"));
                    if (!_lockReported)
                    {
                        _lockReported = true;
                        Report("有程序把默认输出改走了，已自动抢回「" + tgt +
                               "」。不想这样：「设置」页关掉「锁定输出」。", false);
                    }
                }
                catch { }
                finally { _lockBusy = false; }
            });
        }

        private volatile bool _lockBusy;
        private string _lastMissingLogged;

        /// <summary>
        /// 守护一次：只做两件事——
        ///  1) FxSound 在跑 → 关掉（这是它抢默认设备的唯一途径）
        ///  2) 关掉之后，如果默认设备落在 FxSound 虚拟设备/空上 → 还回物理设备
        /// 子进程读状态只在校验关键判断时异步发起（限频 3 分钟），绝不在 UI 线程等待；
        /// 以前每 60 秒同步起一个子进程，正是"每分钟卡一次"的来源（2026-11-24）。
        /// </summary>
        private volatile bool _guardBusy;

        private void AudioGuardTick()
        {
            // 守护留在 UI 线程跑：它 15 秒才一次，读默认名也只有几毫秒（读空有后台线程兜底）。
            // 真正的重活（起子进程）一律异步发起、不等结果 —— UI 线程上不允许出现 WaitForExit（2026-11-24 修复）。
            if (_guardBusy) return;
            _guardBusy = true;
            long t0 = Environment.TickCount64;
            try { AudioGuardWork(); }
            catch (Exception ex) { Log.Write("音频守护异常: " + ex.Message); }
            finally
            {
                _guardBusy = false;
                long ms = Environment.TickCount64 - t0;
                if (ms >= 60) Log.Write("守护一拍: " + ms + "ms（最近一次读默认设备 " + AudioEndpoints.LastReadMs + "ms）" + (string.IsNullOrEmpty(_guardSegDiag) ? "" : " 分段:" + _guardSegDiag));
            }
        }

        private void AudioGuardWork()
        {
            long g0 = Environment.TickCount64; string seg = "";
            void Seg(string n) { long t = Environment.TickCount64; seg += " " + n + "=" + (t - g0) + "ms"; g0 = t; }
            _guardSegDiag = null;
            try { AudioGuardWorkCore(Seg); }
            finally { _guardSegDiag = seg; }
        }

        /// <summary>守护一拍内部各段耗时（>60ms 时随日志输出，定位 UI 卡顿用）。</summary>
        private string _guardSegDiag;

        private void AudioGuardWorkCore(Action<string> seg)
        {
            // 打游戏时只做"最便宜"的一件事：FxSound 在跑就关掉（进程查询，不碰音频栈）。
            // 默认设备巡检/子进程读取这些全部跳过 —— 每 15 秒往音频栈戳一下，在游戏里也是卡顿来源。
            if (_inGameMode)
            {
                try
                {
                    // 只有内置链路才需要 FxSound 让位；① 链路（外部 FxSound）正在用它，别杀
                    if (IsBuiltinTune() && FxSound.IsRunning())
                    {
                        Log.Write("音频守护(游戏内): 内置链路，发现 FxSound 在运行，退出");
                        FxSound.ExitProcess();
                    }
                }
                catch { }
                return;
            }

            // ① 外部 FxSound 链路：守护顺手把它看住（被关掉就重新拉起），否则整条链路失效
            if (!IsBuiltinTune())
            {
                try
                {
                    if (!FxSound.IsRunning())
                    {
                        string fxExe2 = FxSound.LocateExe(_settings.FxExe);
                        if (!string.IsNullOrEmpty(fxExe2) && FxSound.Start(fxExe2, true))
                            Log.Write("音频守护: ① 链路需要 FxSound，已重新启动");
                    }
                }
                catch { }
                return;
            }

            // 先做"只记录不动作"的活：默认输出被外部改掉时留证据。
            // 为什么需要：用户反馈"切完花再、过一会儿又跑回 XIBERIA"，可我们这边一条日志都没有 ——
            // 没有证据就只能瞎猜。这里每 15 秒对比一次，改了就写明白是谁动手的时间点。
            // 本进程 COM 失效期间，UI 线程每读一次要 ~60–95ms，所以这一拍只读一次，
            // 后面两个判断复用这次的结果（以前一拍要读三次，白花 200ms+）。
            string curKnown = null;
            bool uiReadOk = false;
            // 同理退避：COM 失效期间一次读 60–95ms，连续读空就每 4 拍（约 1 分钟）才真读一次。
            string cachedOut = "";
            bool cacheOk = AudioEndpoints.TryGetCachedRenderName(4000, out cachedOut) && !string.IsNullOrEmpty(cachedOut);
            bool guardDoRead = !cacheOk && (_guardReadFailStreak < 2 || (_guardTickNo++ % 4 == 0));
            try
            {
                string curOut = cacheOk ? cachedOut : (guardDoRead ? ReadDefaultOutSlow("音频守护") : "");
                uiReadOk = !string.IsNullOrEmpty(curOut);
                if (!uiReadOk)
                {
                    // 本进程读不到（长期运行后常见）。以前这里在本线程直接起子进程问真话，
                    // 每 60 秒把 UI 线程钉住 235ms —— 这就是"每分钟卡一下"的真正原因（2026-11-24 定位）。
                    // 现在只发起异步请求（限频 3 分钟），并沿用子进程上次读到的值，绝不阻塞。
                    if (guardDoRead && _guardReadFailStreak < int.MaxValue) _guardReadFailStreak++;
                    AudioEndpoints.RequestExternalDefaultName(EDataFlow.eRender, "音频守护：本进程读空");
                    if (AudioEndpoints.LastExternalDefaultNameAgeMs <= 5 * 60 * 1000)
                        curOut = AudioEndpoints.LastExternalDefaultName;
                    if (guardDoRead && _guardReadFailStreak >= 2)
                        NoteDefaultReadFail("音频守护", AudioEndpoints.LastError);
                }
                else { _guardReadFailStreak = 0; NoteDefaultReadOk(curOut); }
                curKnown = curOut;

                if (!string.IsNullOrEmpty(curOut))
                {
                    if (_lastSeenRender != null &&
                        !string.Equals(curOut, _lastSeenRender, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(curOut, _lastPhysicalOutput, StringComparison.OrdinalIgnoreCase))
                        Log.Write("⚠ 默认输出被外部改掉：「" + _lastSeenRender + "」→「" + curOut +
                                  "」（不是本程序切的，记录时间点便于排查）");
                    _lastSeenRender = curOut;
                }
            }
            catch { }
            seg("读默认");

            if (!IsBuiltinTune()) return;
            if ((DateTime.UtcNow - _lastGuardAction).TotalSeconds < 8) return;

            bool acted = false;
            string curDef = curKnown ?? "";
            bool curFx = curDef.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0;

            // 1) FxSound 在跑就关掉（内置模式不需要它，它一跑就会抢默认设备）
            try
            {
                if (FxSound.IsRunning())
                {
                    Log.Write("音频守护: 发现 FxSound 在运行（内置模式不需要它），退出");
                    FxSound.ExitProcess();
                    System.Threading.Thread.Sleep(700);
                    acted = true;
                }
            }
            catch (Exception ex) { Log.Write("音频守护: 退出 FxSound 失败 " + ex.Message); }

            // 2) 默认设备停在 FxSound 虚拟设备（或刚关了 FxSound 需核实）→ 核实后切回物理设备。
            //    本进程的 COM 读数长期运行后会陈旧（读到旧值），必须用子进程核实；
            //    子进程读数可能是上一拍（15 秒前）请求的，所以新鲜度阈值必须大于守护间隔，
            //    否则"请求核实 → 返回 → 下一拍读数又过期 → 再请求"会永远卡在核实里（2026-12-17 修复）。
            if (curFx || acted)
            {
                try
                {
                    string phys = _lastPhysicalOutput;
                    if (string.IsNullOrEmpty(phys)) phys = _settings.LastPhysicalOutput;
                    if (string.IsNullOrEmpty(phys)) phys = PickPhysicalOutput();

                    int age = AudioEndpoints.LastExternalDefaultNameAgeMs;
                    if (age > 25000)
                    {
                        AudioEndpoints.RequestExternalDefaultName(EDataFlow.eRender, "音频守护：FxSound 读数核实");
                        RequestGuardRecheck(1500);
                        return;
                    }
                    string real = AudioEndpoints.LastExternalDefaultName ?? "";
                    bool realEmpty = string.IsNullOrEmpty(real);
                    bool realIsPhys = !realEmpty && string.Equals(real, phys, StringComparison.OrdinalIgnoreCase);
                    bool realIsFx = !realEmpty && real.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (curFx)
                    {
                        // 子进程核实真实默认仍是物理设备 → 本进程读到的是陈旧值，不动作
                        if (string.IsNullOrEmpty(phys) || realIsPhys)
                        {
                            AudioEndpoints.ResetForDiagnostics();
                            Log.Write("音频守护: 本进程读到「" + curDef + "」，子进程核实是「" +
                                      (string.IsNullOrEmpty(phys) ? "没找到物理设备" : (realEmpty ? "读不到" : real)) +
                                      "」→ 判为读数陈旧，不动作");
                            return;
                        }
                        // 2026-12-17：开 Cities Skylines II 后默认输出被反复改回「扬声器 (FxSound Audio Enhancer)」（声音变怪），
                        // 排除到联想 LegionZone 的游戏工具（lenovo_tool_100 音频增强 / lenovo_tool_103 音频方向 + LZAgent 宿主）。
                        // 结束它们（外部 FxSound 链路不会走到这里）再抢回物理设备，避免两边来回夺默认。
                        int killedLz = StopLegionAudioTools();
                        if (killedLz > 0)
                            Log.Write("音频守护: 联想 LegionZone 游戏工具在反复抢默认输出，已结束 " + killedLz + " 个相关进程");
                        // 切设备可能起子进程（几百毫秒），绝不能压在 UI 线程上
                        string phys2 = phys, cur2 = curDef;
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            try
                            {
                                bool ok2 = AudioEndpoints.SetByNameFast(EDataFlow.eRender, phys2, true);
                                if (ok2)
                                {
                                    AudioEndpoints.InvalidateListCache();
                                    AudioEndpoints.NoteExternalDefaultName(phys2);
                                }
                                Log.Write("音频守护: 默认设备停在「" + cur2 + "」（FxSound 虚拟设备）→ 已切回「" + phys2 + "」" + (ok2 ? "" : "（失败）"));
                            }
                            catch (Exception ex2) { Log.Write("音频守护: 切回物理设备异常 " + ex2.Message); }
                        });
                        _lastGuardAction = DateTime.UtcNow;
                        return;
                    }
                    // 刚关掉 FxSound：子进程核实默认还停在 FxSound（或读不到）→ 还回物理设备
                    if ((realIsFx || realEmpty) && !string.IsNullOrEmpty(phys))
                    {
                        string target2 = phys;
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            try
                            {
                                bool ok = AudioEndpoints.SetDefaultByNameRetry(EDataFlow.eRender, target2, true, 4, 300);
                                if (ok)
                                {
                                    AudioEndpoints.InvalidateListCache();
                                    AudioEndpoints.NoteExternalDefaultName(target2);
                                }
                                Log.Write("音频守护: 默认设备「" + (realEmpty ? "空" : real) +
                                          "」→ 还回「" + target2 + "」" + (ok ? "" : "（失败）"));
                            }
                            catch (Exception ex2) { Log.Write("音频守护: 还回默认设备异常 " + ex2.Message); }
                        });
                        _lastGuardAction = DateTime.UtcNow;
                    }
                }
                catch (Exception ex) { Log.Write("音频守护: 恢复默认设备失败 " + ex.Message); }
            }
            seg("可疑处理");

            if (acted) _lastGuardAction = DateTime.UtcNow;
        }

        /// <summary>
        /// 结束联想 LegionZone 的「游戏工具」里会抢默认输出的音频助手（2026-12-17 定位）：
        /// lenovo_tool_100 = audio_boost_simple（音频增强），lenovo_tool_103 = audio_direction_helper（音频方向），
        /// LZAgent = 它们宿主插件所在进程。只在内置调音链路、且确认默认输出真的被改到 FxSound 时调用。
        /// </summary>
        private static int StopLegionAudioTools()
        {
            int n = 0;
            foreach (string name in new[] { "lenovo_tool_100", "lenovo_tool_103", "LZAgent" })
            {
                try
                {
                    foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                    {
                        try { p.Kill(); n++; } catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
                catch { }
            }
            return n;
        }

        /// <summary>子进程核实结果回来后，过一小会儿再让守护跑一拍，不用等 15 秒定时器。</summary>
        private void RequestGuardRecheck(int delayMs)
        {
            if (IsDisposed || !IsHandleCreated) return;
            System.Threading.Tasks.Task.Delay(delayMs).ContinueWith(_ =>
            {
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke(new Action(() => { try { AudioGuardTick(); } catch { } }));
                }
                catch { }
            });
        }

        private void EnsureFxNotRunningForBuiltin(bool report)
        {
            if (!IsBuiltinTune()) return;

            // A 方案（2026-11-17）：**先把默认设备挪回物理设备，再退 FxSound**。
            // 反过来的话，杀掉 FxSound 后系统会先停在它的"孤儿"虚拟设备上，
            // 那几百毫秒音频走的是残留/静音路径，听感就是"先清楚几秒、然后忽然变闷"。
            try { MoveDefaultAwayFromFxSound(); } catch { }

            try
            {
                if (FxSound.IsRunning())
                {
                    Log.Write("内置调音模式：检测到 FxSound 在运行，先退出它（否则它会一直抢默认设备）");
                    FxSound.ExitProcess();
                    System.Threading.Thread.Sleep(700);
                    if (report) Report("已退出 FxSound（内置调音模式不需要它）", false);
                }
            }
            catch (Exception ex) { Log.Write("退出 FxSound 失败: " + ex.Message); }

            // 杀掉之后系统可能又把默认设备挪回孤儿设备，再确认一次
            try { MoveDefaultAwayFromFxSound(); } catch { }

            // 内置链路下不让 FxSound 开机自启：否则每次开机都要"起来→被杀"一次，
            // 用户听到的就是那段多余的过渡。
            try
            {
                if (FxSound.IsAutoStartEnabled())
                {
                    FxSound.SetAutoStart(false);
                    _settings.FxAutoStart = false;
                    Log.Write("内置调音模式：已关闭 FxSound 开机自启（避免开机起来又被杀一次）");
                }
            }
            catch { }
        }

        /// <summary>默认设备如果停在 FxSound 的虚拟设备上，就挪回物理设备。</summary>
        private void MoveDefaultAwayFromFxSound()
        {
            try
            {
                string cur = AudioEndpoints.GetDefaultName(EDataFlow.eRender);
                bool orphan = string.IsNullOrEmpty(cur) ||
                              cur.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!orphan) return;
                string target = PickPhysicalOutput();
                if (string.IsNullOrEmpty(target)) return;
                bool ok = AudioEndpoints.SetDefaultByNameRetry(EDataFlow.eRender, target, true, 5, 300);
                Log.Write("内置调音模式：默认设备原来停在「" + (string.IsNullOrEmpty(cur) ? "空" : cur) +
                          "」，已切回「" + target + "」" + (ok ? "" : "（切换失败）"));
                if (ok)
                {
                    _lastPhysicalOutput = target;
                    _settings.LastPhysicalOutput = target;
                    try { Config.Save(_configPath, _items, _settings); } catch { }
                }
            }
            catch (Exception ex) { Log.Write("恢复物理输出失败: " + ex.Message); }
        }

        /// <summary>挑一台"真实"的输出设备（跳过 FxSound / Nahimic / Steam 这类虚拟设备）。</summary>
        private string PickPhysicalOutput()
        {
            if (!string.IsNullOrEmpty(_lastPhysicalOutput)) return _lastPhysicalOutput;
            if (!string.IsNullOrEmpty(_settings.LastPhysicalOutput) && !IsVirtualName(_settings.LastPhysicalOutput))
                return _settings.LastPhysicalOutput;
            foreach (var it in _items)
                if (it.Type == Kind.Audio && !string.IsNullOrEmpty(it.Device) && !IsVirtualName(it.Device))
                    return it.Device;
            foreach (var e in AudioEndpoints.List(EDataFlow.eRender))
                if (!IsVirtualName(e.Name)) return e.Name;
            return "";
        }

        private static bool IsVirtualName(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            return name.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Nahimic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Steam Streaming", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>调音预设名列表（供热键项编辑对话框的下拉框用）。</summary>
        private List<string> TunePresetNames()
        {
            var list = new List<string>();
            try
            {
                var src = (_tunePresets != null && _tunePresets.Count > 0) ? _tunePresets : Tuning.Load();
                foreach (var p in src) list.Add(p.Name);
            }
            catch { }
            return list;
        }

        private TunePreset CurrentTunePreset()
        {
            int i = _tuneList == null ? -1 : _tuneList.SelectedIndex;
            return (i >= 0 && i < _tunePresets.Count) ? _tunePresets[i] : null;
        }

        private void LoadTunePresets()
        {
            _tunePresets = Tuning.Load();
            _tuneLoading = true;
            try
            {
                if (_tuneList != null)
                {
                    _tuneList.Items.Clear();
                    foreach (var p in _tunePresets) _tuneList.Items.Add(p.Name);
                    if (_tuneList.Items.Count > 0) _tuneList.SelectedIndex = 0;
                }
            }
            finally { _tuneLoading = false; }
            RebuildEqSliders();
        }

        private void ShowTunePreset(int idx)
        {
            if (idx < 0 || idx >= _tunePresets.Count) return;
            var p = _tunePresets[idx];
            int want = p.BandCount == 15 ? 15 : (p.BandCount == 31 ? 31 : 10);
            if (_eqSliders.Count != want) { RebuildEqSliders(); return; }

            _tuneLoading = true;
            try
            {
                _cboBands.SelectedIndex = p.BandCount == 15 ? 1 : (p.BandCount == 31 ? 2 : 0);
                SetSlider(_sMain, _vMain, p.MainVol, 1, " dB", "0");
                SetSlider(_sBass, _vBass, p.Bass, 1, " dB", "0");
                SetSlider(_sClarity, _vClarity, p.Clarity, 1, " dB", "0");
                SetSlider(_sSurround, _vSurround, p.Surround, 1, "", "0");
                SetSlider(_sAmbience, _vAmbience, p.Ambience, 1, "", "0");
                SetSlider(_sDynamic, _vDynamic, p.Dynamic, 1, "", "0");
                SetSlider(_sLevel, _vLevel, p.VolumeLevel, 1, " dB", "0");
                SetSlider(_sBalance, _vBalance, p.Balance, 100, "", "0.0");
                SetSlider(_sQ, _vQ, p.Q, 10, "x", "0.0");

                for (int i = 0; i < _eqSliders.Count && i < p.Bands.Count; i++)
                {
                    int g = Math.Max(-12, Math.Min(12, (int)Math.Round(p.Bands[i].Gain)));
                    _eqSliders[i].Value = g;
                    _eqVals[i].Text = g + " dB";
                }
            }
            finally { _tuneLoading = false; }
        }

        private void SetSlider(TrackBar tb, Label vl, double value, int scale, string unit, string fmt)
        {
            if (tb == null) return;
            int raw = (int)Math.Round(value * scale);
            raw = Math.Max(tb.Minimum, Math.Min(tb.Maximum, raw));
            tb.Value = raw;
            if (vl != null) vl.Text = (raw / (double)scale).ToString(fmt) + unit;
        }

        // ---------------- 预设增删存 ----------------
        private void NewTunePreset()
        {
            string name = "新预设 " + (_tunePresets.Count + 1);
            _tunePresets.Add(TunePreset.Flat(name));
            _tuneLoading = true;
            try
            {
                _tuneList.Items.Add(name);
                _tuneList.SelectedIndex = _tuneList.Items.Count - 1;
            }
            finally { _tuneLoading = false; }
            RebuildEqSliders();
            SaveTunePresets(false);
        }

        private void DeleteTunePreset()
        {
            int i = _tuneList.SelectedIndex;
            if (i < 0 || i >= _tunePresets.Count) return;
            string nm = _tunePresets[i].Name;
            if (MessageBox.Show("删除预设「" + nm + "」？", "确认", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            _tunePresets.RemoveAt(i);
            _tuneLoading = true;
            try { _tuneList.Items.RemoveAt(i); } finally { _tuneLoading = false; }
            if (_tuneList.Items.Count > 0) _tuneList.SelectedIndex = 0;
            RebuildEqSliders();
            SaveTunePresets(false);
        }

        private void ImportTuneFromFac()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 FxSound 预设文件（.fac）";
                dlg.Filter = "FxSound 预设 (*.fac)|*.fac|所有文件 (*.*)|*.*";
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FxSound", "Presets");
                    if (Directory.Exists(dir)) dlg.InitialDirectory = dir;
                }
                catch { }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                var p = Tuning.ImportFac(dlg.FileName);
                if (p == null) { Report("这个 .fac 里没读到 EQ 频段（可能格式不认识）", true); return; }
                string baseName = p.Name;
                int n = 1;
                while (_tunePresets.Exists(x => x.Name == p.Name)) { p.Name = baseName + " #" + (++n); }
                _tunePresets.Add(p);
                _tuneLoading = true;
                try
                {
                    _tuneList.Items.Add(p.Name);
                    _tuneList.SelectedIndex = _tuneList.Items.Count - 1;
                }
                finally { _tuneLoading = false; }
                RebuildEqSliders();
                SaveTunePresets(false);
                Report("已导入 " + p.Name + "（只搬了 EQ，没搬效果量）", false);
            }
        }

        private void SaveTunePresets(bool toast)
        {
            bool ok = Tuning.Save(_tunePresets);
            // 保存的是当前正在用的预设 → 参数文件也要跟上
            try { var cur = CurrentTunePreset(); if (ok && cur != null) RefreshFxDspParams(cur, "保存预设"); } catch { }
            if (toast) Report(ok ? "调音预设已保存（" + _tunePresets.Count + " 个）" : "保存调音预设失败", !ok);
        }

        /// <summary>
        /// 生成并写入 Equalizer APO 配置（按钮、游戏跟随共用）。
        /// 游戏覆盖优先：打游戏期间那台设备的 EQ 用游戏预设，其余设备仍按热键项映射。
        /// </summary>
        private string WriteTuneConfig(out List<string> missing)
        {
            List<string> notes;
            var map = Tuning.BuildDeviceMap(_items, _tunePresets, out missing, out notes);
            foreach (string n in notes) Log.Write("调音: " + n);

            // 游戏覆盖只对 EAPO 系链路有意义；①外部 FxSound 时 EAPO 是放空的，不该再塞预设
            string gameChain = "";
            foreach (var it in _items)
            {
                if (it.Type != Kind.Audio || string.IsNullOrEmpty(it.Device)) continue;
                if (string.Equals(it.Device, _tuneGameDevice, StringComparison.OrdinalIgnoreCase)) { gameChain = EffectiveChain(it); break; }
            }
            if (!string.IsNullOrEmpty(_tuneGameDevice) && !string.IsNullOrEmpty(_tuneGamePreset) && gameChain != "fxsound")
            {
                var gp = _tunePresets.Find(x => string.Equals(x.Name, _tuneGamePreset, StringComparison.OrdinalIgnoreCase));
                if (gp == null)
                    gp = _tunePresets.Find(x => x.Name.IndexOf(_tuneGamePreset, StringComparison.OrdinalIgnoreCase) >= 0);
                if (gp != null)
                {
                    map.RemoveAll(kv => string.Equals(kv.Key, _tuneGameDevice, StringComparison.OrdinalIgnoreCase));
                    map.Add(new KeyValuePair<string, TunePreset>(_tuneGameDevice, gp));
                    Log.Write("调音: 游戏覆盖 [" + _tuneGameDevice + "] → " + gp.Name);
                }
            }

            if (map.Count == 0) return "没有可写入的设备映射";

            // 用不用 FxSound 官方 DSP
            string vst = _settings.FxDsp ? FxDspDllPath : "";
            if (_settings.FxDsp && string.IsNullOrEmpty(vst))
                return "开了「FxSound 官方 DSP」但没找到 fxdsp_vst.dll（先跑 tools/fxsound-dsp/build-fxdsp.ps1）";

            if (!string.IsNullOrEmpty(vst))
            {
                // 关键：参数文件只认"当前正在出声的那台设备"的预设，
                // 原来固定取 map[0]，多设备时会写错预设（切耳机也会把音响的参数顶掉）。
                var chosen = PickActivePreset(map);
                if (WriteFxDspParamsBoth(chosen))
                    Log.Write("FxSound DSP 参数已写: " + FxDspParamsPath + "（预设 " + chosen.Name + "）");
            }
            // 每台设备各自的链路
            var chainByDevice = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in _items)
            {
                if (it.Type != Kind.Audio || string.IsNullOrEmpty(it.Device)) continue;
                if (!chainByDevice.ContainsKey(it.Device)) chainByDevice[it.Device] = EffectiveChain(it);
            }
            // 只要有一台设备用官方 DSP，就确保参数文件是最新的
            bool anyOfficial = false;
            foreach (var kv in chainByDevice) if (kv.Value == "official") { anyOfficial = true; break; }

            RefreshChainUi();
            return EqualizerApo.Write(Tuning.RenderEapoConfig(map,
                string.IsNullOrEmpty(vst) ? null : vst,
                FreeVstChain(),
                chainByDevice));
        }

        /// <summary>这台设备最终走哪条调音链路（设备级覆盖优先，否则用全局）。</summary>
        private string EffectiveChain(HotkeyItem it)
        {
            return Tuning.ResolveChain(IsBuiltinTune(), _settings.FxDsp, _settings.FreeVst, it?.TuneChain);
        }

        /// <summary>免费 VST 近似用的插件列表（只收实际存在的）。</summary>
        private List<string> FreeVstChain()
        {
            return Tuning.FreeVstDlls();
#pragma warning disable CS0162
            var list = new List<string>();
            if (false) { }
            try
            {
                string d = EqualizerApo.LocateConfigDir();
                string vstDir = string.IsNullOrEmpty(d) ? "" : Path.Combine(Path.GetDirectoryName(d), "VSTPlugins");
                if (string.IsNullOrEmpty(vstDir) || !Directory.Exists(vstDir)) return list;
                foreach (string name in new[] { "reacomp-standalone.dll", "loudmax64.dll", "loudmax.dll" })
                {
                    string full = Path.Combine(vstDir, name);
                    if (File.Exists(full)) { list.Add(full); break; }   // 动态只用 ReaComp
                }
                foreach (string name in new[] { "loudmax64.dll", "loudmax.dll" })
                {
                    string full = Path.Combine(vstDir, name);
                    if (File.Exists(full)) { list.Add(full); break; }   // 限幅
                }
            }
            catch { }
            return list;
        }

        /// <summary>链路变了以后，把「热键项」页面的列和状态条一起刷新（不然显示是旧的）。</summary>
        private void RefreshChainUi()
        {
            try
            {
                if (_itemsPipe != null) RefreshItemsStatus();
                if (_list != null && _list.Items.Count > 0) RefreshList();
                if (_cboDevice != null) ReloadTuneDevices();   // 热键项里的设备可能增删了
            }
            catch { }
        }

        /// <summary>从设备→预设映射里挑出"当前正在用的那台设备"对应的预设。</summary>
        private TunePreset PickActivePreset(List<KeyValuePair<string, TunePreset>> map)
        {
            string cur = "";
            try { cur = AudioEndpoints.GetDefaultName(EDataFlow.eRender); } catch { }

            // 用户最近一次手动应用的预设优先（同一设备有多条热键项时尤其重要）
            if (!string.IsNullOrEmpty(_tuneAppliedPreset) && !string.IsNullOrEmpty(_tuneAppliedDevice) &&
                !string.IsNullOrEmpty(cur) && string.Equals(cur, _tuneAppliedDevice, StringComparison.OrdinalIgnoreCase))
            {
                var mem = _tunePresets.Find(x => string.Equals(x.Name, _tuneAppliedPreset, StringComparison.OrdinalIgnoreCase));
                if (mem != null) return mem;
            }
            if (!string.IsNullOrEmpty(cur))
                foreach (var kv in map)
                    if (string.Equals(kv.Key, cur, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return map[0].Value;
        }

        /// <summary>
        /// <summary>
        /// 写 FxSound DSP 参数 —— **双写**。
        /// 为什么：fxdsp_vst.dll 里这个路径是编译期硬编码的
        ///   C:\ProgramData\HotkeysPro\fxdsp-params.txt
        /// 程序改名成 AudioMon3tr 之后我们写的是新目录，插件却还在读老目录，
        /// 于是"切预设没反应"（2026-11-16 实测）。等插件重编前，两边都写。
        /// </summary>
        private bool WriteFxDspParamsBoth(TunePreset preset)
        {
            if (preset == null) return false;
            string pp = FxDspParamsPath;
            if (string.IsNullOrEmpty(pp)) return false;

            bool ok = Tuning.WriteFxDspParams(preset, pp);

            try
            {
                string legacy = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "HotkeysPro", "fxdsp-params.txt");
                string dir = Path.GetDirectoryName(legacy);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                Tuning.WriteFxDspParams(preset, legacy);
            }
            catch (Exception ex) { Log.Write("写兼容参数文件失败: " + ex.Message); }

            return ok;
        }

        /// 只刷新 FxSound DSP 的参数文件（不重写 EAPO 配置）。
        /// 用在：切设备、拖滑杆、切预设 —— 这些只影响"当前这套参数"，不需要动 Device 块。
        /// </summary>
        private void RefreshFxDspParams(TunePreset preset, string reason)
        {
            if (!_settings.FxDsp || preset == null) return;
            if (WriteFxDspParamsBoth(preset))
            {
                Log.Write("FxSound DSP 参数刷新（" + reason + "）: " + preset.Name);
                // 记住"用户最后一次明确选的预设"，否则下次重写配置会被映射里的第一个顶回去
                try { _tuneAppliedDevice = AudioEndpoints.GetDefaultName(EDataFlow.eRender); } catch { }
                _tuneAppliedPreset = preset.Name;
            }
            else
                Log.Write("FxSound DSP 参数刷新失败: " + FxDspParamsPath);
        }

        /// <summary>游戏开始：把该设备的 EQ 换成游戏预设（只在内置调音模式下有意义）。</summary>
        private void ApplyGameTune(string device, string presetName)
        {
            if (!IsBuiltinTune() || string.IsNullOrEmpty(device) || string.IsNullOrEmpty(presetName)) return;
            _tuneGameDevice = device;
            _tuneGamePreset = presetName;
            List<string> miss;
            string err = WriteTuneConfig(out miss);
            if (err != null) Log.Write("调音(游戏覆盖)失败: " + err);
            else Log.Write("调音: 已把 [" + device + "] 切换到游戏预设「" + presetName + "」");
        }

        /// <summary>游戏结束/回退：清掉游戏覆盖，恢复常驻映射。</summary>
        private void ClearGameTune()
        {
            if (string.IsNullOrEmpty(_tuneGameDevice)) return;
            Log.Write("调音: 清除游戏覆盖 [" + _tuneGameDevice + "] → 恢复常驻预设");
            _tuneGameDevice = null;
            _tuneGamePreset = null;
            if (!IsBuiltinTune()) return;
            List<string> miss;
            string err = WriteTuneConfig(out miss);
            if (err != null) Log.Write("调音(恢复)失败: " + err);
        }

        /// <summary>当前该用在哪台设备上：优先上次切到的物理输出，否则第一台不是虚拟设备的音频项。</summary>
        private string TuneTargetDevice()
        {
            if (!string.IsNullOrEmpty(_lastPhysicalOutput) && !IsVirtualName(_lastPhysicalOutput))
                return _lastPhysicalOutput;
            if (!string.IsNullOrEmpty(_settings.LastPhysicalOutput) && !IsVirtualName(_settings.LastPhysicalOutput))
                return _settings.LastPhysicalOutput;
            foreach (var it in _items)
                if (it.Type == Kind.Audio && !string.IsNullOrEmpty(it.Device) && !IsVirtualName(it.Device))
                    return it.Device;
            return "";
        }

        /// <summary>
        /// 把左侧选中的预设，直接设成"这台设备"的预设并立刻生效。
        /// 为什么需要这个按钮：面板里选预设只是"编辑哪个预设"，
        /// 真正决定声音的是热键项里「调音预设」那一列（切设备时按它重写配置），
        /// 用户很容易以为选中就生效了。
        /// </summary>
        private void ApplySelectedToDevice()
        {
            var p = CurrentTunePreset();
            if (p == null) { Report("先在左边选一个预设", true); return; }

            string dev = TuneSelectedDevice();
            if (string.IsNullOrEmpty(dev)) { Report("先在「调音设备」里选一台设备", true); return; }

            // 找到这台设备对应的音频热键项
            HotkeyItem target = null;
            foreach (var it in _items)
            {
                if (it.Type != Kind.Audio || string.IsNullOrEmpty(it.Device)) continue;
                if (string.Equals(it.Device, dev, StringComparison.OrdinalIgnoreCase)) { target = it; break; }
            }
            if (target == null)
            {
                Report("热键项里没有「" + dev + "」这一条，先到「热键项」页给它填上设备", true);
                return;
            }

            target.FxPreset = p.Name;
            SaveTunePresets(false);
            try { Config.Save(_configPath, _items, _settings); } catch { }
            Log.Write("调音: 把「" + dev + "」的预设设为「" + p.Name + "」");

            List<string> missing;
            string err = WriteTuneConfig(out missing);
            RefreshTuneStatus();
            if (err != null) { Report(err, true); return; }
            Report("已生效：" + dev + " → " + p.Name, false, 2600);
        }

        /// <summary>把「设备 → 预设」映射整体写进 Equalizer APO。</summary>
        private void ApplyTuneToEapo(bool toast)
        {
            SaveTunePresets(false);
            List<string> missing;
            string err0 = WriteTuneConfig(out missing);
            RefreshTuneStatus();
            if (err0 != null) { if (toast) Report(err0, true); return; }

            Log.Write("调音已写入 Equalizer APO");
            string msg = "已写入 Equalizer APO 配置";
            if (missing.Count > 0) msg += "（有 " + missing.Count + " 个预设名找不到：" + string.Join(" / ", missing.ToArray()) + "）";
            if (toast) Report(msg, missing.Count > 0);
        }

        /// <summary>
        /// 一键获取 Equalizer APO：没安装包就下载（约 11 MB），有了就以管理员身份启动安装向导。
        /// 安装向导里要勾选要处理的输出设备（花再 / 耳机…），装完可能需要重启。
        /// </summary>
        private void InstallEapo()
        {
            if (EqualizerApo.Installed)
            {
                Report("Equalizer APO 已经装好了，直接点「写入 Equalizer APO」就行", false);
                RefreshTuneStatus();
                return;
            }

            if (EqualizerApo.InstallerReady)
            {
                string tipRun = "安装包已经下载好了。现在运行安装程序？" + Environment.NewLine + Environment.NewLine
                          + "① 向导里请勾选要处理的输出设备（花再 / 耳机 / 头戴…）" + Environment.NewLine
                          + "② 安装完成可能需要重启一次" + Environment.NewLine
                          + "③ 装完回到这个页面点「写入 Equalizer APO」";
                if (MessageBox.Show(tipRun,
                        "运行安装程序", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                string err = EqualizerApo.RunInstaller();
                Report(err ?? "已启动安装程序：请在向导里勾选设备，装完回来点「写入 Equalizer APO」", err != null);
                RefreshTuneStatus();
                return;
            }

            string tipDl = "要从 SourceForge 官方项目下载 Equalizer APO 安装包吗？（约 11 MB）" + Environment.NewLine + Environment.NewLine
                          + "它是免费开源的系统级 EQ 引擎，装一次以后就不用管了。";
            if (MessageBox.Show(tipDl,
                    "下载 Equalizer APO", MessageBoxButtons.OKCancel) != DialogResult.OK) return;

            Report("正在下载 Equalizer APO…", false);
            Task.Run(() =>
            {
                long lastShown = 0;
                string err;
                bool ok = EqualizerApo.DownloadInstaller((got, total) =>
                {
                    if (got - lastShown < 1024 * 1024) return;      // 每 1MB 更新一次提示
                    lastShown = got;
                    long g = got, t = total;
                    string msg = "正在下载 Equalizer APO… " + (g / 1024 / 1024) + " MB" +
                                 (t > 0 ? (" / " + (t / 1024 / 1024) + " MB（" + (g * 100 / t) + "%）") : "");
                    Ui(() => Report(msg, false, 4000));
                }, out err);

                if (!ok) { Ui(() => Report(err, true)); return; }

                Ui(() =>
                {
                    RefreshTuneStatus();
                    string tipRun2 = "安装包下载完成。现在运行安装程序？" + Environment.NewLine + Environment.NewLine
                                    + "① 向导里勾选要处理的输出设备（花再 / 耳机 / 头戴…）" + Environment.NewLine
                                    + "② 装完可能需要重启一次" + Environment.NewLine
                                    + "③ 回来点「写入 Equalizer APO」即可";
                    if (MessageBox.Show(tipRun2,
                            "运行安装程序", MessageBoxButtons.OKCancel) == DialogResult.OK)
                    {
                        string e2 = EqualizerApo.RunInstaller();
                        Report(e2 ?? "已启动安装程序：请在向导里勾选设备", e2 != null);
                    }
                });
            });
        }

        private void RefreshTuneStatus()
        {
            if (_tuneStatus == null) return;
            int ci = CurrentChainIndex();
            HighlightChain(ci);
            OnTuneDeviceChanged();

            string chainName = ChainNames[ci].Substring(2);
            string extra = "";
            if (ci == 3 && string.IsNullOrEmpty(FxDspDllPath)) { chainName = "官方 DSP（找不到插件！）"; }
            if (ci == 0) extra = "（FxSound 必须在运行；不用 EAPO）";
            else extra = "（" + (EqualizerApo.Installed ? "Equalizer APO 已就绪" : "Equalizer APO 未安装") + "）";
            _tuneStatus.Text = "当前: " + chainName + extra + "   ｜   预设 " + (_tunePresets == null ? 0 : _tunePresets.Count) + " 个";
            bool errDsp = (ci == 3 && string.IsNullOrEmpty(FxDspDllPath));
            _tuneStatus.Tag = errDsp ? "apple:danger" : "apple:success";
            _tuneStatus.ForeColor = errDsp ? AppleTheme.Danger : AppleTheme.Success;

            // 只有官方 DSP 能真正处理这三项 —— 别的链路把它们灰掉，避免"拖了没反应"
            bool officialOnly = (ci == 3);
            // 环境(Ambience) 目前两种链路都用不了：原生做不到，官方 DSP 会卡死 → 一律禁用
            if (_sAmbience != null) { _sAmbience.Enabled = false; _vAmbience.ForeColor = AppleTheme.TextSecondary; }
            if (_sDynamic != null)  { _sDynamic.Enabled  = officialOnly; _vDynamic.ForeColor  = officialOnly ? AppleTheme.Text : AppleTheme.TextSecondary; }
            if (_sLevel != null)    { _sLevel.Enabled    = officialOnly; _vLevel.ForeColor    = officialOnly ? AppleTheme.Text : AppleTheme.TextSecondary; }

            if (_lblChainHint != null)
            {
                _lblChainHint.Text = ci == 3 ? "" :
                    (ci == 2 ? "免费 VST：动态用 ReaComp，强度要在 Equalizer APO 的编辑器里调" :
                     (ci == 0 ? "外部 FxSound：切设备会驱动 FxSound.exe（会有短暂断音）" : "原生 EQ：只有 10 段 EQ + 高低架，没有清晰度/动态/音量均衡"));
                _lblChainHint.Visible = _lblChainHint.Text.Length > 0;
            }

            if (_tuneActive != null)
            {
                string eff = "";
                try
                {
                    string cfg = EqualizerApo.ReadOurConfig();
                    var sb2 = new System.Text.StringBuilder();
                    foreach (string ln in cfg.Split((char)10))
                    {
                        string t2 = ln.Trim();
                        if (!t2.StartsWith("# ----")) continue;
                        if (sb2.Length > 0) sb2.Append("   ");
                        sb2.Append(t2.Substring(6).Trim());
                    }
                    eff = sb2.ToString();
                }
                catch { }
                _tuneActive.Text = string.IsNullOrEmpty(eff)
                    ? "当前没有写入任何设备（点右上「写入配置」）"
                    : ("当前生效: " + eff);
                _tuneActive.ForeColor = string.IsNullOrEmpty(eff) ? Color.Firebrick : Color.FromArgb(30, 90, 30);
            }
        }
    }
}
