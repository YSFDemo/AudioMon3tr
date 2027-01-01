using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AudioMon3tr
{
    /// <summary>项目类型（配置文件里的 type 字段）。</summary>
    public static class Kind
    {
        public const string Audio = "audio";        // 切换输出设备（可带关联麦克风 / FxSound 预设）
        public const string Mic = "mic";            // 切换输入设备（麦克风）
        public const string WallPause = "wallPause";// 墙纸暂停（保留在显存里）
        public const string WallPlay = "wallPlay";  // 墙纸播放
        public const string WallStop = "wallStop";  // 墙纸停止（unload，释放显存）
        public const string FxToggle = "fxToggle";  // 开关 FxSound
        public const string Exec = "exec";          // 运行程序 / 打开链接 / 执行命令
        public const string FxPreset = "fxPreset";  // 切换 FxSound 预设

        public static string Display(string type)
        {
            switch (type)
            {
                case Audio: return "音频输出";
                case Mic: return "麦克风";
                case WallPause: return "墙纸·暂停";
                case WallPlay: return "墙纸·播放";
                case WallStop: return "墙纸·停止";
                case FxToggle: return "FxSound 开关";
                case FxPreset: return "FxSound 预设";
                case Exec: return "运行程序/命令";
                default: return type;
            }
        }

        public static string[] All = { Audio, Mic, FxPreset, FxToggle, WallPause, WallPlay, WallStop, Exec };

        public static string Normalize(string t)
        {
            if (string.IsNullOrEmpty(t)) return Audio;
            t = t.Trim();
            foreach (var k in All)
                if (string.Equals(k, t, StringComparison.OrdinalIgnoreCase))
                    return k;
            // 兼容旧配置里可能出现的写法
            if (string.Equals(t, "output", StringComparison.OrdinalIgnoreCase)) return Audio;
            if (string.Equals(t, "input", StringComparison.OrdinalIgnoreCase)) return Mic;
            return Audio;
        }
    }

    public class HotkeyItem
    {
        public string Label = "";
        public string Type = Kind.Audio;
        public string Hotkey = "";      // AHK 风格文本，如 ^F2 / ^!PgDn
        public string Device = "";      // audio=输出设备友好名 / mic=输入设备友好名 / fxPreset=预设名
        public string Mic = "";         // audio 专用：关联的默认输入设备（空=不动麦克风）
        public string FxPreset = "";    // audio 专用：切换后要应用的 FxSound 预设（空=不动）
        public string FxPower = "";     // audio 专用：""=不动 FxSound / "on"=打开 / "off"=关闭
        // audio 专用：这台设备走哪条调音链路 ""=跟随全局 / official=官方DSP / native=EAPO原生 / freevst=免费VST / fxsound=外部FxSound
        public string TuneChain = "";
        // exec 专用：要运行的命令（程序路径 / 网址 / 完整命令行），以及工作目录
        public string Cmd = "";
        public string WorkDir = "";

        // 运行时状态（不写进配置）
        public bool HotkeyRegistered;
        public string HotkeyError = "";

        public HotkeyItem Clone()
        {
            return new HotkeyItem
            {
                Label = Label, Type = Type, Hotkey = Hotkey,
                Device = Device, Mic = Mic, FxPreset = FxPreset, FxPower = FxPower, TuneChain = TuneChain,
                Cmd = Cmd, WorkDir = WorkDir
            };
        }
    }

    /// <summary>程序级设置（写在配置文件顶部的 # @key=value 指令行里）。</summary>
    public class AppSettings
    {
        public string WePath = "";          // Wallpaper Engine 的 wallpaper64.exe
        public string FxExe = "";           // FxSound.exe
        public bool ClickRowRuns = true;    // 点击列表行即执行（沿用旧脚本习惯）
        public bool StartMinimized = true;  // 启动后只留托盘
        public string RunLevel = AutoStart.RunLevelAdmin; // 开机自启档位：user=普通权限 / admin=管理员最高权限
        public bool ShowToast = true;       // 执行后弹出提示
        public bool MicAllRoles = true;     // 麦克风是否同时设为 控制台/多媒体/通信 三种角色
        public bool FxAutoStart = false;
        public bool FxExitWhenOff = true;   // 关掉 FxSound 时顺便退出它的进程    // 让 FxSound 跟 Windows 一起启动（并最小化到托盘）
        public bool GameFollow = true;      // 游戏启动/退出时自动套用/回退配置
        public bool UnmuteOnSwitch = true;  // 防呆：切过去的目标设备如果是静音/0%，自动解除
        public int SilentFloor = 30;        // 防呆：解除静音时，若音量是 0% 就抬到这么多
        public string FxBypassPreset = "Default";  // 「关增益」用的预设（Default = 全 0，等于旁路）
        // 调音引擎：fxsound = 沿用 FxSound 的预设；builtin = 用内置调音面板（走 Equalizer APO）
        public string TuneEngine = "fxsound";
        // 上次成功切到的物理输出设备（内置模式退出 FxSound 后用它恢复）
        public string LastPhysicalOutput = "";
        // 锁定输出：有人（如 XIBERIA Audio Center / Nahimic）把默认输出改走时，自动抢回上一次切的设备
        public bool LockOutput = true;
        // 兜底输出：目标设备已经不在（拔掉了/被禁用）时要切到哪台。空=自动挑一台物理设备
        public string FallbackOutput = "";
        // OBS 录制控制
        public bool ObsEnabled = true;
        public string ObsHotkey = "Alt+F9";
        public string ObsFolder = "";
        public bool ObsAutoStart = false;
        // 用 FxSound 官方 DSP（VST 插件）代替 EAPO 原生 EQ
        public bool FxDsp = false;
        public string FxDspDll = "";
        public string FxDspParams = "";
        // 免费 VST 近似模式（没有官方 DSP 时的替代）：ReaComp 动态 + LoudMax 限幅
        public bool FreeVst = false;
        // 任务栏歌词条
        public bool LyricsWidget = false;
        public int LyricsX = -1, LyricsY = -1;
        public bool LitePanel = false;   // FxSound 风格迷你面板
        public bool TaskbarWidget = false; // 任务栏媒体控件（对标 FluentFlyout）
        // —— 以下照抄 FluentFlyout 的 TaskbarWidget* 设置 ——
        public int TbPos = 2;              // 0=左 1=中 2=右
        public bool TbOnTaskbar = true;     // true=贴进任务栏；false=悬浮在任务栏上方
        public bool TaskbarIcon = true;     // 是否在任务栏显示程序自己的图标（关=只在托盘）
        public bool TbFixedWidth = false;  // 固定宽度（否则按内容）
        public int TbWidth = 470;
        public bool TbControls = true;     // 显示上一首/播放/下一首
        public bool TbVisualizer = true;   // 显示跳动的音频条
        public bool TbScrolling = true;    // 歌名滚动
        public bool TbHideWhenIdle = false;// 没在播放就整个隐藏
        public bool TbBlur = false;        // 圆角底色（默认关 = 背景完全透明）
        public int TbOpacity = 100;        // 整个小组件不透明度（0~100）
        public int TbOffsetX = 0;           // 自定义位置像素（正=往左，负=往右挤）
        public int TbWaveWidth = 78;       // 音频波浪宽度
        public bool TbControlsRight = false; // 控制键在波浪右边
        public bool TbPauseOverlay = false;  // 暂停时变暗
        public int TbSource = 2;           // 0=自绘（旧） 1=外部 FluentFlyout.exe 2=内置 FluentFlyout（WPF 嵌入，默认）
        public string FluentExe = "";       // FluentFlyout.exe 路径
        // OBS 常驻后台：被关掉就自动拉起来
        public bool ObsKeepAlive = true;
        // ---- 花再 Halo PixelBar 屏（时间 + 天气）----
        // 2026-11-24 起改成**原生 USB HID 直连**（协议见开发文档 §7），不再依赖 EDIFIER TempoHub，
        // 因此老的 @edifierSync/@edifierExe/@edifierHours 三个键废除（读取时只做迁移，不再写回）。
        public bool PixelSync = true;           // 总开关：后台按下面的间隔自动同步
        public bool PixelAutoStartSync = true;  // 每次启动本程序时先同步一次（开机自启时即"开机同步"）
        public int PixelTimeMin = 5;            // 校时间隔（分钟），0 = 不自动校时
        public int PixelWeatherMin = 240;       // 天气间隔（分钟），0 = 不自动推天气
        public string PixelLocMode = "city";    // ip = IP 自动定位 / city = 从城市列表选 / custom = 手写文本
        public string PixelCity = "北京";       // city 模式用的城市名
        public string PixelText = "";           // custom 模式用的天气文本（如：气温23℃，晴）
        public int Pixel12h = 0;

        // ---- 界面外观（system=跟随系统 / light / dark）----
        public string UiTheme = "system";

        // ---- 联想拯救者电源模式（性能模式 / Fn+Q 那套档位）----
        public string PowerCycleHotkey = "^!q";   // 循环切换电源模式的热键（默认 Ctrl+Alt+Q；空=不挂）
        public string PowerCycleModes = "1,2,3";  // 参与循环的档位顺序（值用逗号分隔）
        public string PowerModeHotkeys = "";      // 每个档位单独绑的热键，如 "1=^!1;3=^!3"
                // 0 = 24 小时制，1 = 12 小时制
        public bool FreezeOnStop = true;    // 墙纸「停止」时先把当前画面定格成静态壁纸（@freezeOnStop=0 可关）

        // ---- DLC：旋钮接管 ----
        public bool DlcEnabled = false;
        public string DlcHotkey = "";
        public bool DlcCenter = false;      // 弹窗放屏幕中间（否则右下角）
        public int DlcWheelStep = 3;        // 滚轮每格调多少 %
        public int DlcFinePx = 10;          // 微调：每多少像素 = 1%
        public bool DlcFxSync = true;       // 接管时让 FluentFlyout 的音量条弹出来
        public int DlcHoldMs = 150;         // 按住多久才进入接管（毫秒），松开即退出
        public bool DlcUseKeys = true;      // true=发音量键（FluentFlyout 自己的路径，跟手）；false=直接改端点（精确 1%）
    }

    /// <summary>配置文件读写：制表符分隔，兼容旧版 hotkeys 的 config.txt（GBK / UTF-8 都能读）。</summary>
    public static class Config
    {
        public static readonly string[] Header =
        {
            "# AudioMon3tr 配置   (制表符分隔, 可用记事本直接改)",
            "# 格式: 名称<TAB>类型<TAB>热键<TAB>设备<TAB>关联麦克风<TAB>FxSound预设<TAB>FxSound电源",
            "# 类型: audio=切输出(可带关联麦克风+预设) | mic=切麦克风 | fxToggle=开关FxSound | fxPreset=切预设 | wallPause | wallPlay",
            "# audio 的 FxSound电源: 留空=不动, on=打开FxSound, off=关闭FxSound（切到音响就开、切到耳机就关，很方便）",
            "# 热键写法: ^F2=Ctrl+F2   ^!PgDn=Ctrl+Alt+PgDn   #F3=Win+F3   F5=F5",
            "# 以 # 开头的行是注释; 下面的 @ 行是程序设置"
        };

        // ---------- 编码自适应读取（UTF-8 / UTF-16 / GBK） ----------
        public static string ReadTextAuto(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
                return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
                return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(b);
            }
            catch (DecoderFallbackException)
            {
                return FromCodePage(b, 936);   // 简体中文 ANSI
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int MultiByteToWideChar(uint codePage, uint dwFlags, byte[] lpMultiByteStr,
            int cbMultiByte, StringBuilder lpWideCharStr, int cchWideChar);

        public static string FromCodePage(byte[] bytes, int codePage)
        {
            if (bytes == null || bytes.Length == 0) return "";
            int need = MultiByteToWideChar((uint)codePage, 0, bytes, bytes.Length, null, 0);
            if (need <= 0) return "";
            var sb = new StringBuilder(need);
            int got = MultiByteToWideChar((uint)codePage, 0, bytes, bytes.Length, sb, need);
            if (got <= 0) return "";
            return sb.ToString(0, got);
        }

        public static void WriteText(string path, string text)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, text, new UTF8Encoding(true));
        }

        // ---------- 装 / 卸 ----------
        public static void Load(string path, List<HotkeyItem> items, AppSettings settings)
        {
            items.Clear();
            if (!File.Exists(path)) return;
            string text = ReadTextAuto(path);
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r').Trim();
                if (line.Length == 0) continue;

                if (line.StartsWith("#"))
                {
                    string d = line.TrimStart('#').Trim();
                    if (d.StartsWith("@")) ParseDirective(d.Substring(1).Trim(), settings);
                    continue;
                }

                string[] f = line.Split('\t');
                if (f.Length < 3) continue;
                var it = new HotkeyItem
                {
                    Label = f[0].Trim(),
                    Type = Kind.Normalize(f[1]),
                    Hotkey = f[2].Trim(),
                    Device = f.Length >= 4 ? f[3].Trim() : "",
                    Mic = f.Length >= 5 ? f[4].Trim() : "",
                    FxPreset = f.Length >= 6 ? f[5].Trim() : "",
                    FxPower = f.Length >= 7 ? f[6].Trim().ToLowerInvariant() : "",
                    TuneChain = f.Length >= 8 ? f[7].Trim().ToLowerInvariant() : "",
                    Cmd = f.Length >= 9 ? f[8].Trim() : "",
                    WorkDir = f.Length >= 10 ? f[9].Trim() : ""
                };
                if (it.FxPower != "on" && it.FxPower != "off") it.FxPower = "";
                if (it.Label.Length == 0) it.Label = Kind.Display(it.Type);
                // 墙纸 / 开关项不需要设备字段
                if (it.Type == Kind.WallPause || it.Type == Kind.WallPlay || it.Type == Kind.WallStop || it.Type == Kind.FxToggle)
                {
                    it.Device = ""; it.Mic = ""; it.FxPreset = ""; it.FxPower = "";
                }
                if (it.Type == Kind.Mic || it.Type == Kind.FxPreset) { it.Mic = ""; it.FxPreset = ""; it.FxPower = ""; }
                if (it.Type == Kind.Exec) { it.Device = ""; it.Mic = ""; it.FxPreset = ""; it.FxPower = ""; it.TuneChain = ""; }
                items.Add(it);
            }
        }

        private static void ParseDirective(string s, AppSettings st)
        {
            int eq = s.IndexOf('=');
            if (eq <= 0) return;
            string k = s.Substring(0, eq).Trim();
            string v = s.Substring(eq + 1).Trim();
            switch (k.ToLowerInvariant())
            {
                case "wepath": st.WePath = v; break;
                case "fxexe": st.FxExe = v; break;
                case "clickrun": st.ClickRowRuns = v != "0"; break;
                case "startminimized": st.StartMinimized = v != "0"; break;
                case "runlevel": st.RunLevel = AutoStart.NormalizeLevel(v); break;
                case "showtoast": st.ShowToast = v != "0"; break;
                case "micallroles": st.MicAllRoles = v != "0"; break;
                case "fxautostart": st.FxAutoStart = v != "0"; break;
                case "fxexitwhenoff": st.FxExitWhenOff = v != "0"; break;
                case "gamefollow": st.GameFollow = v != "0"; break;
                case "unmuteonswitch": st.UnmuteOnSwitch = v != "0"; break;
                case "silentfloor": { int n; if (int.TryParse(v, out n)) st.SilentFloor = n; break; }
                case "fxbypasspreset": st.FxBypassPreset = v; break;
                case "freezeonstop": st.FreezeOnStop = v != "0"; break;
                case "tuneengine": st.TuneEngine = v; break;
                case "lastoutput": st.LastPhysicalOutput = v; break;
                case "lockoutput": st.LockOutput = v != "0"; break;
                case "fallbackoutput": st.FallbackOutput = v; break;
                case "obsenabled": st.ObsEnabled = v != "0"; break;
                case "obshotkey": st.ObsHotkey = v; break;
                case "obsfolder": st.ObsFolder = v; break;
                case "obsautostart": st.ObsAutoStart = v != "0"; break;
                case "fxdsp": st.FxDsp = v != "0"; break;
                case "fxdspdll": st.FxDspDll = v; break;
                case "fxdsparams": st.FxDspParams = v; break;
                case "freevst": st.FreeVst = v != "0"; break;
                case "lyricswidget": st.LyricsWidget = v != "0"; break;
                case "litepanel": st.LitePanel = v != "0"; break;
                case "taskbarwidget": st.TaskbarWidget = v != "0"; break;
                case "tbpos": int.TryParse(v, out st.TbPos); break;
                case "tbontaskbar": st.TbOnTaskbar = v != "0"; break;
                case "taskbaricon": st.TaskbarIcon = v != "0"; break;
                case "tbfixedwidth": st.TbFixedWidth = v != "0"; break;
                case "tbwidth": int.TryParse(v, out st.TbWidth); break;
                case "tbcontrols": st.TbControls = v != "0"; break;
                case "tbvisualizer": st.TbVisualizer = v != "0"; break;
                case "tbscrolling": st.TbScrolling = v != "0"; break;
                case "tbhidewhenidle": st.TbHideWhenIdle = v != "0"; break;
                case "tbblur": st.TbBlur = v != "0"; break;
                case "tbopacity": int.TryParse(v, out st.TbOpacity); break;
                case "tboffsetx": int.TryParse(v, out st.TbOffsetX); break;
                case "tbwavewidth": int.TryParse(v, out st.TbWaveWidth); break;
                case "tbcontrolsright": st.TbControlsRight = v != "0"; break;
                case "tbpauseoverlay": st.TbPauseOverlay = v != "0"; break;
                case "tbsource": int.TryParse(v, out st.TbSource); break;
                case "fluentexe": st.FluentExe = v; break;
                case "lyricsx": int.TryParse(v, out st.LyricsX); break;
                case "lyricsy": int.TryParse(v, out st.LyricsY); break;
                case "obskeepalive": st.ObsKeepAlive = v != "0"; break;
                // ---- 花再音响屏（原生 HID）----
                case "pixelsync": st.PixelSync = v != "0"; break;
                case "pixelautostartsync": st.PixelAutoStartSync = v != "0"; break;
                case "pixeltimemin": { int n; if (int.TryParse(v, out n) && n >= 0 && n <= 1440) st.PixelTimeMin = n; break; }
                case "pixelweathermin": { int n; if (int.TryParse(v, out n) && n >= 0 && n <= 10080) st.PixelWeatherMin = n; break; }
                case "pixellocmode": st.PixelLocMode = NormalizeLocMode(v); break;
                case "pixelcity": st.PixelCity = v; break;
                case "pixeltext": st.PixelText = v; break;
                case "pixel12h": st.Pixel12h = v != "0" ? 1 : 0; break;
                // ---- 界面外观 ----
                case "uitheme": st.UiTheme = AppleTheme.Normalize(v); break;
                // ---- 联想拯救者电源模式 ----
                case "powercyclehotkey": st.PowerCycleHotkey = v; break;
                case "powercyclemodes": st.PowerCycleModes = v; break;
                case "powermodehotkeys": st.PowerModeHotkeys = v; break;
                // 老机制（靠静默重启 EDIFIER TempoHub 下发时间）已废除：只读出来做迁移，不再保存
                case "edifiersync": if (v != "0") st.PixelSync = true; break;
                case "edifierexe": break;
                case "edifierhours": break;
                case "dlcenabled": st.DlcEnabled = v != "0"; break;
                case "dlchotkey": st.DlcHotkey = v; break;
                case "dlccenter": st.DlcCenter = v != "0"; break;
                case "dlcwheelstep": { int n; if (int.TryParse(v, out n)) st.DlcWheelStep = n; break; }
                case "dlcfinepx": { int n; if (int.TryParse(v, out n)) st.DlcFinePx = n; break; }
                case "dlcfxsync": st.DlcFxSync = v != "0"; break;
                case "dlcholdms": { int n; if (int.TryParse(v, out n)) st.DlcHoldMs = n; break; }
                case "dlcusepath": st.DlcUseKeys = v != "0"; break;
            }
        }

        /// <summary>定位方式只接受 ip / city / custom 三种，其它一律当 city。</summary>
        public static string NormalizeLocMode(string v)
        {
            string t = (v ?? "").Trim().ToLowerInvariant();
            return (t == "ip" || t == "city" || t == "custom") ? t : "city";
        }

        public static void Save(string path, List<HotkeyItem> items, AppSettings settings)
        {
            var sb = new StringBuilder();
            foreach (string h in Header) sb.Append(h).Append("\r\n");
            sb.Append("# @wePath=").Append(settings.WePath ?? "").Append("\r\n");
            sb.Append("# @fxExe=").Append(settings.FxExe ?? "").Append("\r\n");
            sb.Append("# @clickRun=").Append(settings.ClickRowRuns ? "1" : "0").Append("\r\n");
            sb.Append("# @startMinimized=").Append(settings.StartMinimized ? "1" : "0").Append("\r\n");
            sb.Append("# @runLevel=").Append(AutoStart.NormalizeLevel(settings.RunLevel)).Append("\r\n");
            sb.Append("# @showToast=").Append(settings.ShowToast ? "1" : "0").Append("\r\n");
            sb.Append("# @micAllRoles=").Append(settings.MicAllRoles ? "1" : "0").Append("\r\n");
            sb.Append("# @fxAutoStart=").Append(settings.FxAutoStart ? "1" : "0").Append("\r\n");
            sb.Append("# @fxExitWhenOff=").Append(settings.FxExitWhenOff ? "1" : "0").Append("\r\n");
            sb.Append("# @gameFollow=").Append(settings.GameFollow ? "1" : "0").Append("\r\n");
            sb.Append("# @unmuteOnSwitch=").Append(settings.UnmuteOnSwitch ? "1" : "0").Append("\r\n");
            sb.Append("# @silentFloor=").Append(settings.SilentFloor).Append("\r\n");
            sb.Append("# @fxBypassPreset=").Append(settings.FxBypassPreset ?? "Default").Append("\r\n");
            sb.Append("# @freezeOnStop=").Append(settings.FreezeOnStop ? "1" : "0").Append("\r\n");
            sb.Append("# @lastOutput=").Append(settings.LastPhysicalOutput ?? "").Append(Environment.NewLine);
            sb.Append("# @lockOutput=").Append(settings.LockOutput ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @fallbackOutput=").Append(settings.FallbackOutput ?? "").Append(Environment.NewLine);
            sb.Append("# @obsEnabled=").Append(settings.ObsEnabled ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @obsHotkey=").Append(string.IsNullOrEmpty(settings.ObsHotkey) ? "Alt+F9" : settings.ObsHotkey).Append(Environment.NewLine);
            sb.Append("# @obsKeepAlive=").Append(settings.ObsKeepAlive ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @pixelSync=").Append(settings.PixelSync ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @pixelAutoStartSync=").Append(settings.PixelAutoStartSync ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @pixelTimeMin=").Append(settings.PixelTimeMin).Append(Environment.NewLine);
            sb.Append("# @pixelWeatherMin=").Append(settings.PixelWeatherMin).Append(Environment.NewLine);
            sb.Append("# @pixelLocMode=").Append(NormalizeLocMode(settings.PixelLocMode)).Append(Environment.NewLine);
            sb.Append("# @pixelCity=").Append(settings.PixelCity ?? "").Append(Environment.NewLine);
            sb.Append("# @pixelText=").Append(settings.PixelText ?? "").Append(Environment.NewLine);
            sb.Append("# @pixel12h=").Append(settings.Pixel12h != 0 ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @uiTheme=").Append(AppleTheme.Normalize(settings.UiTheme)).Append(Environment.NewLine);
            sb.Append("# @powerCycleHotkey=").Append(settings.PowerCycleHotkey ?? "").Append(Environment.NewLine);
            sb.Append("# @powerCycleModes=").Append(settings.PowerCycleModes ?? "").Append(Environment.NewLine);
            sb.Append("# @powerModeHotkeys=").Append(settings.PowerModeHotkeys ?? "").Append(Environment.NewLine);
            sb.Append("# @fxDsp=").Append(settings.FxDsp ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @fxDspDll=").Append(settings.FxDspDll ?? "").Append(Environment.NewLine);
            sb.Append("# @tbPos=").Append(settings.TbPos).Append(Environment.NewLine);
            sb.Append("# @tbOnTaskbar=").Append(settings.TbOnTaskbar ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @taskbarIcon=").Append(settings.TaskbarIcon ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @tbFixedWidth=").Append(settings.TbFixedWidth ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @tbWidth=").Append(settings.TbWidth).Append(Environment.NewLine);
            sb.Append("# @tbControls=").Append(settings.TbControls ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @tbVisualizer=").Append(settings.TbVisualizer ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @tbScrolling=").Append(settings.TbScrolling ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @tbHideWhenIdle=").Append(settings.TbHideWhenIdle ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @tbOpacity=").Append(settings.TbOpacity).Append(Environment.NewLine);
            sb.Append("# @tbOffsetX=").Append(settings.TbOffsetX).Append(Environment.NewLine);
            sb.Append("# @tbWaveWidth=").Append(settings.TbWaveWidth).Append(Environment.NewLine);
            sb.Append("# @tbControlsRight=").Append(settings.TbControlsRight ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @tbPauseOverlay=").Append(settings.TbPauseOverlay ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @tbSource=").Append(settings.TbSource).Append(Environment.NewLine);
            sb.Append("# @fluentExe=").Append(settings.FluentExe ?? "").Append(Environment.NewLine);
            sb.Append("# @tbBlur=").Append(settings.TbBlur ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @taskbarWidget=").Append(settings.TaskbarWidget ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @litePanel=").Append(settings.LitePanel ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @lyricsWidget=").Append(settings.LyricsWidget ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @lyricsX=").Append(settings.LyricsX).Append(Environment.NewLine);
            sb.Append("# @lyricsY=").Append(settings.LyricsY).Append(Environment.NewLine);
            sb.Append("# @freeVst=").Append(settings.FreeVst ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @fxDspParams=").Append(settings.FxDspParams ?? "").Append(Environment.NewLine);
            sb.Append("# @obsAutoStart=").Append(settings.ObsAutoStart ? "1" : "0").Append(Environment.NewLine);
            sb.Append("# @obsFolder=").Append(settings.ObsFolder ?? "").Append(Environment.NewLine);
            sb.Append("# @tuneEngine=").Append(string.IsNullOrEmpty(settings.TuneEngine) ? "fxsound" : settings.TuneEngine).Append(Environment.NewLine);
            sb.Append("# @dlcEnabled=").Append(settings.DlcEnabled ? "1" : "0").Append("\r\n");
            sb.Append("# @dlcHotkey=").Append(settings.DlcHotkey ?? "").Append("\r\n");
            sb.Append("# @dlcCenter=").Append(settings.DlcCenter ? "1" : "0").Append("\r\n");
            sb.Append("# @dlcWheelStep=").Append(settings.DlcWheelStep).Append("\r\n");
            sb.Append("# @dlcFinePx=").Append(settings.DlcFinePx).Append("\r\n");
            sb.Append("# @dlcFxSync=").Append(settings.DlcFxSync ? "1" : "0").Append("\r\n");
            sb.Append("# @dlcHoldMs=").Append(settings.DlcHoldMs).Append("\r\n");
            sb.Append("# @dlcUsePath=").Append(settings.DlcUseKeys ? "1" : "0").Append("\r\n");
            foreach (var it in items)
            {
                sb.Append(Clean(it.Label)).Append('\t')
                  .Append(it.Type).Append('\t')
                  .Append(Clean(it.Hotkey)).Append('\t')
                  .Append(Clean(it.Device)).Append('\t')
                  .Append(Clean(it.Mic)).Append('\t')
                  .Append(Clean(it.FxPreset)).Append('\t')
                  .Append(Clean(it.FxPower)).Append('\t')
                  .Append(Clean(it.Cmd)).Append('\t')
                  .Append(Clean(it.WorkDir)).Append("\r\n");
            }
            WriteText(path, sb.ToString());
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        /// <summary>从旧版 hotkeys 的 config.txt 导入（同目录上一级的 config.txt）。</summary>
        public static bool TryImportLegacy(string legacyPath, List<HotkeyItem> items)
        {
            if (!File.Exists(legacyPath)) return false;
            var tmp = new List<HotkeyItem>();
            Load(legacyPath, tmp, new AppSettings());
            if (tmp.Count == 0) return false;
            items.Clear();
            items.AddRange(tmp);
            return true;
        }
    }
}
