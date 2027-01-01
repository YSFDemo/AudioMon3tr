using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AudioMon3tr
{
    internal static class Program
    {
        public static bool ForceTray;

        [DllImport("kernel32.dll")] private static extern bool AttachConsole(int dwProcessId);
        [DllImport("kernel32.dll")] private static extern bool AllocConsole();

        [STAThread]
        private static void Main(string[] args)
        {
            bool consoleMode = args.Length > 0 && args[0].StartsWith("--") &&
                               args[0] != "--tray";
            if (consoleMode)
            {
                // 注意：被别的程序以"重定向输出"方式启动时（比如音频守护读状态），
                // 千万不能 AllocConsole —— 否则每 spawn 一次就弹一个黑框。
                if (!AttachConsole(-1))
                {
                    if (!Console.IsOutputRedirected && !Console.IsErrorRedirected) AllocConsole();
                }
                Cli.Run(args);
                return;
            }

            ForceTray = Array.Exists(args, a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));

            bool createdNew;
            using (var mutex = new Mutex(true, "AudioMon3tr.SingleInstance.v1", out createdNew))
            {
                if (!createdNew)
                {
                    Cli.ActivateExistingWindow();
                    return;
                }
                Migration.RunOnce();          // 改名后把老数据（%APPDATA%\HotkeysPro 等）搬过来
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s3, e3) =>
                {
                    Log.Write("未处理异常(UI): " + e3.Exception);
                    string msg = "程序内部出错了（已记进日志，可以点「继续」接着用）：\r\n\r\n"
                               + e3.Exception.Message + "\r\n\r\n日志: " + Log.Path;
                    MessageBox.Show(msg, "AudioMon3tr", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                };
                AppDomain.CurrentDomain.UnhandledException += (s3, e3) =>
                    Log.Write("未处理异常(域): " + e3.ExceptionObject);

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try
                {
                    Application.Run(new MainForm());
                }
                catch (Exception ex)
                {
                    MessageBox.Show("程序异常退出：\r\n" + ex, "AudioMon3tr", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }

    /// <summary>命令行诊断模式（不影响正常使用）：--list / --fx / --fx-on / --fx-off / --fx-preset=名 / --set-output=名 / --set-mic=名 / --suggest</summary>
    internal static class Cli
    {
        private static readonly List<string> LogPaths = new List<string>();

        private static List<string> Paths()
        {
            if (LogPaths.Count == 0)
            {
                try
                {
                    string dir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                    LogPaths.Add(Path.Combine(dir, "AudioMon3tr.cli.txt"));
                }
                catch { }
                try { LogPaths.Add(Path.Combine(Path.GetTempPath(), "AudioMon3tr.cli.txt")); } catch { }
            }
            return LogPaths;
        }

        public static void Out(string s)
        {
            try { Console.WriteLine(s); } catch { }
            foreach (string p in Paths())
            {
                try { File.AppendAllText(p, s + "\r\n", new UTF8Encoding(false)); } catch { }
            }
        }

        public static void ActivateExistingWindow()
        {
            IntPtr h = NativeMethods.FindWindow(null, "AudioMon3tr 音频管家");
            if (h != IntPtr.Zero)
            {
                NativeMethods.ShowWindow(h, 5 /*SW_SHOW*/);
                NativeMethods.SetForegroundWindow(h);
            }
        }

        public static void Run(string[] args)
        {
            foreach (string p in Paths()) { try { File.Delete(p); } catch { } }
            Out("AudioMon3tr 诊断输出  " + DateTime.Now);
            try
            {
                string cmd = args[0].ToLowerInvariant();
                int eqPos = cmd.IndexOf('=');
                if (eqPos > 0) cmd = cmd.Substring(0, eqPos);
                switch (cmd)
                {
                    case "--help":
                    case "-h":
                    case "/?":
                        Out("AudioMon3tr [--tray]  | 不加参数=打开主界面");
                        Out("  --list                     列出当前输出/麦克风设备");
                        Out("  --suggest                  给出“输出↔麦克风”自动配对建议");
                        Out("  --fx                       显示 FxSound 状态与预设列表");
                        Out("  --fx-on / --fx-off         开关 FxSound");
                        Out("  --fx-preset=预设名          切换 FxSound 预设");
                        Out("  --set-output=设备名          切换默认输出设备");
                        Out("  --set-mic=设备名             切换默认麦克风");
                        break;

                    case "--list":
                        DumpDevices();
                        break;

                    case "--default":
                        Out("默认输出设备: " + AudioEndpoints.GetDefaultName(EDataFlow.eRender, ERole.eConsole));
                        Out("默认麦克风:   " + AudioEndpoints.GetDefaultName(EDataFlow.eCapture, ERole.eConsole));
                        Out("  输出-多媒体: " + AudioEndpoints.GetDefaultName(EDataFlow.eRender, ERole.eMultimedia));
                        Out("  输出-通信:   " + AudioEndpoints.GetDefaultName(EDataFlow.eRender, ERole.eCommunications));
                        Out("  麦克风-通信: " + AudioEndpoints.GetDefaultName(EDataFlow.eCapture, ERole.eCommunications));
                        Out("FxSound 进程数: " + Process.GetProcessesByName("FxSound").Length);
                        break;

                    case "--volume":
                        Out("主音量 = " + Volume.Get() + "%" + (Volume.IsMuted() ? " (静音)" : ""));
                        break;

                    case "--volume-up":
                        {
                            int d = 3; int.TryParse(Value(args[0]), out d);
                            Volume.Step(d);
                            Out("主音量 → " + Volume.Get() + "%");
                        }
                        break;

                    case "--volume-down":
                        {
                            int d = 3; int.TryParse(Value(args[0]), out d);
                            Volume.Step(-d);
                            Out("主音量 → " + Volume.Get() + "%");
                        }
                        break;

                    case "--volume-set":
                        {
                            int v; if (!int.TryParse(Value(args[0]), out v)) { Out("用法: --volume-set=50"); break; }
                            bool ok = Volume.Set(v);
                            Out("Set(" + v + ") " + (ok ? "成功" : "失败") + "，LastError=" + (AudioEndpoints.LastError ?? ""));
                            Out("当前默认输出: " + AudioEndpoints.GetDefaultName(EDataFlow.eRender));
                            Out("主音量 → " + Volume.Get() + "%");
                        }
                        break;

                    case "--unify":
                        Out(AudioEndpoints.UnifyRoles());
                        break;

                    case "--tray-list":
                        {
                            var list = TrayIcons.Load();
                            Out("后台图标 " + list.Count + " 个：");
                            foreach (var g in list)
                                Out("  " + (g.Promoted ? "[显示]" : "[隐藏]") + " " + g.Name + "  " + g.Exe);
                        }
                        break;

                    case "--tray-show":
                        {
                            string who = Value(args[0]);
                            var list = TrayIcons.Load();
                            int n = 0;
                            foreach (var g in list)
                                if (g.Name.IndexOf(who, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    g.Exe.IndexOf(who, StringComparison.OrdinalIgnoreCase) >= 0)
                                { if (TrayIcons.SetVisible(g.Exe, true)) n++; Out("已设为显示: " + g.Name); }
                            Out("共 " + n + " 项（一般立刻生效；不动的话再重启一次资源管理器）");
                        }
                        break;

                    case "--tray-hide":
                        {
                            string who = Value(args[0]);
                            var list = TrayIcons.Load();
                            int n = 0;
                            foreach (var g in list)
                                if (g.Name.IndexOf(who, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    g.Exe.IndexOf(who, StringComparison.OrdinalIgnoreCase) >= 0)
                                { if (TrayIcons.SetVisible(g.Exe, false)) n++; Out("已设为隐藏: " + g.Name); }
                            Out("共 " + n + " 项（一般立刻生效；不动的话再重启一次资源管理器）");
                        }
                        break;

                    case "--wpf-widget-demo":
                        {
                            // ③ WPF 小组件接入验证：显示 8 秒示例数据后自动关闭
                            var wf = WpfWidgetHostForm.Instance;
                            wf.ShowDemo();
                            Out("wpf widget demo 结束");
                        }
                        break;

                    case "--selftest":
                        SelfTest();
                        break;

                    case "--games-scan":
                        {
                            var found = GameScanner.ScanAll();
                            Out("扫描到 " + found.Count + " 个游戏：");
                            foreach (var g in found) Out("  [" + g.Source + "] " + g.Name + "  →  " + g.Exe);
                        }
                        break;

                    case "--games":
                        {
                            var list = new List<GameProfile>();
                            GameConfig.Load(Path.Combine(MainForm.AppDir, "games.txt"), list);
                            Out("游戏跟随配置 " + list.Count + " 条：" + (list.Count == 0 ? "（games.txt 还没有内容）" : ""));
                            foreach (var g in list)
                                Out("  " + (g.Enabled ? "[√]" : "[×]") + " " + g.Name + "  进程=" + g.ProcessName +
                                    "  " + g.Summary() + "\n       " + g.Exe);
                        }
                        break;

                    case "--suggest":
                        DumpSuggest();
                        break;

                    case "--fx":
                        if (Value(args[0]) == "refresh") FxSound.RefreshStatus(FxSound.LocateExe(""));
                        DumpFx();
                        break;

                    case "--fx-on":
                    case "--fx-off":
                        Out(SetFx(cmd == "--fx-on"));
                        break;

                    case "--fx-toggle":
                    {
                        string exe = FxSound.LocateExe("");
                        bool? live = FxSound.GetLivePower(exe);
                        Out("实时电源=" + (live.HasValue ? (live.Value ? "开" : "关") : "未知"));
                        bool target = !(live ?? false);
                        Out("→ 切换为: " + (target ? "开" : "关"));
                        string e = FxSound.SetPower(exe, target);
                        if (e != null) { Out("失败: " + e); break; }
                        Thread.Sleep(500);
                        bool? after = FxSound.GetLivePower(exe);
                        Out("结果: 电源=" + (after.HasValue ? (after.Value ? "开" : "关") : "未知") +
                            (after.HasValue && after.Value == target ? "  ✔ 正确" : "  ✘ 没生效"));
                        break;
                    }

                    case "--wall":
                    {
                        // --wall=stop|play|pause   直接触发墙纸动作（不经过热键，方便排查/脚本调用）
                        string act = Value(args[0]).ToLowerInvariant();
                        string appDir2 = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                        var st0 = new AppSettings();
                        string cfgPath2 = Path.Combine(appDir2, "audiomon3tr.txt");
                        if (File.Exists(cfgPath2))
                        {
                            var tmp2 = new List<HotkeyItem>();
                            Config.Load(cfgPath2, tmp2, st0);
                        }
                        string we = WallpaperEngine.Locate(st0.WePath);
                        if (string.IsNullOrEmpty(we)) { Out("找不到 Wallpaper Engine，请在配置里填 @wePath"); break; }
                        Out("Wallpaper Engine: " + we);
                        if (act == "stop")
                        {
                            DesktopFreeze.SaveWallpaperBefore();
                            bool shot = DesktopFreeze.Capture(DesktopFreeze.FreezeFile);
                            Out("定格截图: " + (shot ? ("成功 → " + DesktopFreeze.FreezeFile) : "失败"));
                            bool set = shot && DesktopFreeze.SetWallpaper(DesktopFreeze.FreezeFile, true);
                            Out("设为桌面壁纸: " + (set ? "成功（跨屏 Span 样式）" : "失败"));
                            Out(WallpaperEngine.Control(we, "stop", out var e0) ? "Wallpaper Engine: 已停止" : ("停止失败: " + e0));
                        }
                        else if (act == "play")
                        {
                            Out(WallpaperEngine.Control(we, "play", out var e1) ? "Wallpaper Engine: 已播放" : ("播放失败: " + e1));
                            System.Threading.Thread.Sleep(1200);
                            Out("还原原桌面壁纸: " + (DesktopFreeze.RestoreWallpaperBefore() ? "已还原" : "无需还原"));
                        }
                        else if (act == "pause")
                        {
                            Out(WallpaperEngine.Control(we, "pause", out var e2) ? "Wallpaper Engine: 已暂停" : ("暂停失败: " + e2));
                        }
                        else Out("用法: --wall=stop | --wall=play | --wall=pause");
                        break;
                    }

                    case "--tuning":
                    {
                        // --tuning            查看 Equalizer APO 状态 + 现有预设
                        // --tuning=write      按热键项里的「设备+预设」写入 EAPO 配置
                        // --tuning=import     从 FxSound 的 demo6.fac 导入一个预设
                        string sub = Value(args[0]).ToLowerInvariant();
                        Out("Equalizer APO: " + EqualizerApo.Describe());
                        var presets = Tuning.Load();
                        if (sub == "import")
                        {
                            var pf = Tuning.ImportFac(null);
                            if (pf == null) { Out("导入失败：没找到 FxSound 的 .fac 预设文件"); break; }
                            if (!presets.Exists(x => x.Name == pf.Name)) presets.Add(pf);
                            Out("已导入: " + pf.Name + "  (" + pf.Bands.Count + " 段)");
                            Tuning.Save(presets);
                            Out("已保存到 " + Tuning.PresetFile);
                        }
                        if (sub == "importall")
                        {
                            int skipped2;
                            var added2 = Tuning.ImportAllFromFxSound(presets, out skipped2);
                            Out("从 FxSound 预设目录导入: 新增 " + added2.Count + " 个，跳过 " + skipped2 + " 个");
                            foreach (string an in added2) Out("  + " + an);
                            Tuning.Save(presets);
                            Out("已保存到 " + Tuning.PresetFile);
                        }
                        if (sub == "download")
                        {
                            Out("开始从 SourceForge 下载 Equalizer APO 安装包…");
                            long last = 0;
                            string derr;
                            bool dok = EqualizerApo.DownloadInstaller((got, total) =>
                            {
                                if (got - last < 1024 * 1024) return;
                                last = got;
                                Out("  " + (got / 1024 / 1024) + " MB" +
                                    (total > 0 ? (" / " + (total / 1024 / 1024) + " MB") : ""));
                            }, out derr);
                            Out(dok ? ("下载完成: " + EqualizerApo.InstallerPath) : ("下载失败: " + derr));
                        }
                        if (sub == "install")
                        {
                            Out(EqualizerApo.RunInstaller() ?? "已启动安装程序（请在弹出的向导里勾选设备）");
                        }
                        Out("预设 " + presets.Count + " 个:");
                        foreach (var tp in presets)
                        {
                            var sb2 = new StringBuilder();
                            foreach (var b in tp.Bands) sb2.Append(b.Freq.ToString("0.##") + ":" + b.Gain.ToString("0.#") + " ");
                            Out("  [" + tp.Name + "]  前级 " + tp.Preamp.ToString("0.##") + " dB   " + sb2);
                        }
                        if (sub == "write" || sub == "import")
                        {
                            string appDir3 = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                            var st3 = new AppSettings();
                            var items3 = new List<HotkeyItem>();
                            string cfg3 = Path.Combine(appDir3, "audiomon3tr.txt");
                            if (File.Exists(cfg3)) Config.Load(cfg3, items3, st3);
                            List<string> miss, notes2;
                            var map = Tuning.BuildDeviceMap(items3, presets, out miss, out notes2);
                            foreach (string n2 in notes2) Out("  兜底: " + n2);
                            Out("待写入映射: " + map.Count + " 条" + (miss.Count > 0 ? ("，找不到预设: " + string.Join(" / ", miss.ToArray())) : ""));
                            if (map.Count > 0)
                            {
                                // FxSound 官方 DSP（VST）
                                string vstPath = "";
                                if (st3.FxDsp)
                                {
                                    vstPath = st3.FxDspDll;
                                    if (string.IsNullOrEmpty(vstPath) || !File.Exists(vstPath))
                                    {
                                        string cd = EqualizerApo.LocateConfigDir();
                                        if (!string.IsNullOrEmpty(cd))
                                        {
                                            string cand = Path.Combine(Path.GetDirectoryName(cd), "VSTPlugins", "fxdsp_vst.dll");
                                            if (File.Exists(cand)) vstPath = cand;
                                        }
                                    }
                                    if (string.IsNullOrEmpty(vstPath) || !File.Exists(vstPath))
                                    {
                                        Out("警告: 开了 FxSound DSP 但找不到 fxdsp_vst.dll，回退到原生 EQ");
                                        vstPath = "";
                                    }
                                    else
                                    {
                                        string pp = st3.FxDspParams;
                                        if (string.IsNullOrEmpty(pp))
                                        {
                                            pp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                                              "AudioMon3tr", "fxdsp-params.txt");
                                            try { Directory.CreateDirectory(Path.GetDirectoryName(pp)); } catch { }
                                        }
                                        var pick = map[0].Value;
                                        string curDev = AudioEndpoints.GetDefaultName(EDataFlow.eRender);
                                        if (!string.IsNullOrEmpty(curDev))
                                            foreach (var kv in map)
                                                if (string.Equals(kv.Key, curDev, StringComparison.OrdinalIgnoreCase)) { pick = kv.Value; break; }
                                        bool pw = Tuning.WriteFxDspParams(pick, pp);
                                        Out("FxSound DSP 参数: " + pp + " (写入" + (pw ? "成功" : "失败") + ", 预设 " + pick.Name + ")");
                                    }
                                }
                                // 每台设备的链路（和 GUI 用同一套解析）
                                var chainMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                                bool bBuiltin = string.Equals(st3.TuneEngine, "builtin", StringComparison.OrdinalIgnoreCase);
                                foreach (var it in items3)
                                {
                                    if (it.Type != Kind.Audio || string.IsNullOrEmpty(it.Device)) continue;
                                    if (!chainMap.ContainsKey(it.Device))
                                        chainMap[it.Device] = Tuning.ResolveChain(bBuiltin, st3.FxDsp, st3.FreeVst, it.TuneChain);
                                }
                                string content = Tuning.RenderEapoConfig(map,
                                    string.IsNullOrEmpty(vstPath) ? null : vstPath,
                                    Tuning.FreeVstDlls(),
                                    chainMap);
                                string err = EqualizerApo.Write(content);
                                Out(err == null ? ("已写入: " + EqualizerApo.OurConfigPath) : ("写入失败: " + err));
                                if (err == null)
                                {
                                    Out("---- 已写入 " + EqualizerApo.OurConfigPath + " ----");
                                }
                                Out("---- 生成内容 ----");
                                foreach (string ln in content.Replace("\r", "").Split('\n')) Out(ln);
                            }
                        }
                        break;
                    }

                    case "--obs":
                    {
                        string sub2 = Value(args[0]);
                        string exe2 = ObsClient.FindObsExe();
                        Out("OBS exe: " + (string.IsNullOrEmpty(exe2) ? "(没找到)" : exe2));
                        Out("OBS 进程: " + (ObsClient.IsObsRunning() ? "运行中" : "未运行"));
                        Out("WebSocket 服务器(配置): " + (ObsClient.ServerEnabledInConfig ? "已启用" : "未启用"));
                        Out("WebSocket 密码: " + (string.IsNullOrEmpty(ObsClient.ReadPasswordFromObsConfig()) ? "(无)" : "已从 OBS 配置读取"));
                        bool okc = ObsClient.EnsureConnected();
                        Out("连接: " + (okc ? "成功" : "失败 —— " + ObsClient.LastError));
                        if (okc)
                        {
                            var st2 = ObsClient.GetRecordStatus();
                            if (st2 != null)
                                Out("录制状态: " + (st2.Active ? (st2.Paused ? "已暂停" : "录制中") : "未录制") + " (" + st2.State + ")");
                            else
                            {
                                Out("录制状态: 读取失败 —— " + ObsClient.LastError);
                                Out("原始响应: " + ObsClient.LastResponseJson);
                            }
                            string dir2 = ObsClient.GetRecordDirectory();
                            Out("录制目录: " + (string.IsNullOrEmpty(dir2) ? "(读不到)" : dir2));
                        }
                        if (sub2 == "start") Out(ObsClient.StartRecord() ? "已开始录制" : ("失败: " + ObsClient.LastError));
                        if (sub2 == "stop") Out(ObsClient.StopRecord() ? "已停止录制" : ("失败: " + ObsClient.LastError));
                        if (sub2 == "pause") Out(ObsClient.PauseRecord() ? "已暂停" : ("失败: " + ObsClient.LastError));
                        if (sub2 == "resume") Out(ObsClient.ResumeRecord() ? "已继续" : ("失败: " + ObsClient.LastError));
                        if (sub2 == "launch") Out(ObsClient.LaunchObs() ?? "已启动 OBS");
                        break;
                    }

                    case "--roles":
                        Out("输出角色: " + AudioEndpoints.DescribeDefaults(EDataFlow.eRender));
                        Out("麦克风角色: " + AudioEndpoints.DescribeDefaults(EDataFlow.eCapture));
                        break;

                    case "--uninstall-final":
                        {
                            string d = Value(args[0]);
                            if (!string.IsNullOrEmpty(d)) Uninstaller.FinalDelete(d);
                            break;
                        }

                    case "--cleanup-only":
                        {
                            // 安装包卸载器调用：只清残留（自启/快捷方式/登记/EAPO/老目录），不删自己
                            string r = Uninstaller.Run(false, true, MainForm.AppDir, false);
                            Log.Write("[卸载] " + r);
                            Out(r);
                            break;
                        }

                    case "--uninstall-silent":
                        {
                            // 设置页「卸载本程序…」：主进程已退出，这里是拷到 %TEMP% 的那份副本，
                            // 无对话框、不留窗口，清完自己删自己（FinalDelete）
                            string r = Uninstaller.Run(false, true, MainForm.AppDir, true);
                            Log.Write("[卸载] " + r);
                            Out(r);
                            break;
                        }

                    case "--uninstall":
                        {
                            if (MessageBox.Show(
                                    Uninstaller.Preview(false) + Environment.NewLine + "确定要卸载并删除本程序吗？",
                                    "卸载 AudioMon3tr", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                                break;
                            string r = Uninstaller.Run(false, false, MainForm.AppDir, true);
                            MessageBox.Show(r, "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            break;
                        }

                    case "--sweep":
                        {
                            string devHint2 = "";
                            foreach (string a3 in args)
                                if (a3.StartsWith("--dev=", StringComparison.OrdinalIgnoreCase))
                                    devHint2 = a3.Substring(6);
                            Sweep.Run(devHint2);
                            break;
                        }

                    case "--measure":
                        {
                            double secs = 2.4;
                            string sv = Value(args[0]);
                            if (!string.IsNullOrEmpty(sv)) double.TryParse(sv, out secs);
                            string devHint = "";
                            foreach (string a2 in args)
                                if (a2.StartsWith("--dev=", StringComparison.OrdinalIgnoreCase))
                                    devHint = a2.Substring(6);
                            Measure.Run(secs, devHint);
                            break;
                        }

                    case "--pixel-info":
                    case "--pixel-time":
                    case "--pixel-weather":
                    case "--pixel-sync":
                    {
                        // 花再 Halo PixelBar 屏：原生 HID 直连校时 / 推天气（不再重启 TempoHub）
                        string appDir3 = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                        var stP = new AppSettings();
                        string cfgPath3 = Path.Combine(appDir3, "audiomon3tr.txt");
                        if (File.Exists(cfgPath3))
                        {
                            var tmp3 = new List<HotkeyItem>();
                            Config.Load(cfgPath3, tmp3, stP);
                        }
                        string mode = args[0].ToLowerInvariant();
                        if (mode == "--pixel-info") Out(PixelBarSync.Probe());
                        else if (mode == "--pixel-time") Out(PixelBarSync.SyncNow(stP, true, false));
                        else if (mode == "--pixel-weather") Out(PixelBarSync.SyncNow(stP, false, true));
                        else Out(PixelBarSync.SyncNow(stP, true, true));
                        break;
                    }

                                                            case "--power-list":
                    case "--power-get":
                    case "--power-set":
                    case "--power-cycle":
                    {
                        // 联想拯救者电源模式（需要管理员；本程序 manifest 已是 requireAdministrator）
                        string pmode = args[0].ToLowerInvariant();
                        int pmodeEq = pmode.IndexOf('=');            // 支持 --power-set=3 这种写法
                        if (pmodeEq > 0) pmode = pmode.Substring(0, pmodeEq);
                        if (!LegionPower.IsAdmin())
                        {
                            Out("需要管理员权限：请在提权的命令行/终端里运行，或直接双击本程序（会自动请求 UAC）。");
                            break;
                        }
                        if (pmode == "--power-list")
                        {
                            Out(LegionPower.Probe());
                            break;
                        }
                        if (pmode == "--power-get")
                        {
                            string err;
                            int cur = LegionPower.GetMode(out err);
                            Out(cur == LegionPower.Unknown ? ("读不到当前电源模式: " + err) : ("当前电源模式: " + LegionPower.NameOf(cur) + "（值 " + cur + "）"));
                            break;
                        }
                        if (pmode == "--power-set")
                        {
                            int want;
                            string rawSet = Value(args[0]);                       // 支持 --power-set=3
                            if (string.IsNullOrWhiteSpace(rawSet) && args.Length > 1) rawSet = args[1];  // 也支持 --power-set 3
                            if (!int.TryParse((rawSet ?? "").Trim(), out want))
                            {
                                Out("用法: --power-set <值>，值取 1 安静 / 2 均衡 / 3 野兽 / 224 超能 / 255 自定义");
                                break;
                            }
                            int actual;
                            string err;
                            if (LegionPower.SetMode(want, out actual, out err))
                                Out("已切换: " + LegionPower.NameOf(actual) + "（值 " + actual + "）" + (actual != want ? "  ← 固件把 " + want + " 映射成了 " + actual : ""));
                            else
                                Out("切换失败: " + err);
                            break;
                        }
                        // --power-cycle：按配置里的顺序循环下一档
                        {
                            string appDir4 = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                            var stW = new AppSettings();
                            string cfgPath4 = Path.Combine(appDir4, "audiomon3tr.txt");
                            if (File.Exists(cfgPath4))
                            {
                                var tmp4 = new List<HotkeyItem>();
                                Config.Load(cfgPath4, tmp4, stW);
                            }
                            var order = LegionPower.ParseCycle(stW.PowerCycleModes);
                            if (order.Count == 0) { Out("配置里没有参与循环的档位（@powerCycleModes 为空）"); break; }
                            string err2;
                            int cur2 = LegionPower.GetMode(out err2);
                            if (cur2 == LegionPower.Unknown) { Out("读不到当前电源模式: " + err2); break; }
                            int next = LegionPower.NextInCycle(cur2, order);
                            int actual2;
                            string err3;
                            if (LegionPower.SetMode(next, out actual2, out err3))
                                Out("循环切换: " + LegionPower.NameOf(cur2) + " → " + LegionPower.NameOf(actual2) + "（值 " + actual2 + "）");
                            else
                                Out("循环切换失败: " + err3);
                            break;
                        }
                    }

                    case "--set-default-sta":
                    {
                        // 诊断：在 STA 线程里切设备，复现 GUI 的失败
                        string want2 = Value(args[0]).Trim();
                        bool ok2 = false;
                        var th = new System.Threading.Thread(() =>
                        {
                            try
                            {
                                AudioEndpoints.ResetForDiagnostics();
                                Out("STA 线程切换前: " + AudioEndpoints.GetDefaultName(EDataFlow.eRender));
                                ok2 = AudioEndpoints.SetDefaultByNameRetry(EDataFlow.eRender, want2, true, 3, 300);
                                Out("STA 线程切换后: " + AudioEndpoints.GetDefaultName(EDataFlow.eRender));
                                Out("STA 结果: " + (ok2 ? "成功" : "失败") + " " + (AudioEndpoints.LastError ?? ""));
                            }
                            catch (Exception ex) { Out("STA 异常: " + ex.Message); }
                        });
                        th.SetApartmentState(System.Threading.ApartmentState.STA);
                        th.Start();
                        th.Join(15000);
                        break;
                    }

                    case "--set-default":
                    {
                        // --set-default=花再   （诊断用：直接走程序自己的切换逻辑）
                        string want = Value(args[0]).Trim();
                        if (want.Length == 0) { Out("用法: --set-default=设备名片段"); break; }
                        var hit = AudioEndpoints.FindByName(EDataFlow.eRender, want);
                        Out("目标: " + want);
                        Out("匹配: " + (hit == null ? "找不到" : (hit.Name + "  " + hit.Id)));
                        if (hit == null)
                        {
                            Out("可用输出设备:");
                            foreach (var e2 in AudioEndpoints.List(EDataFlow.eRender)) Out("  - " + e2.Name);
                            break;
                        }
                        Out("切换前: " + AudioEndpoints.GetDefaultName(EDataFlow.eRender));
                        bool ok = AudioEndpoints.SetDefaultByNameRetry(EDataFlow.eRender, want, true, 3, 300);
                        Out("切换后: " + AudioEndpoints.GetDefaultName(EDataFlow.eRender));
                        Out("结果: " + (ok ? "成功" : "失败") + "  " + (AudioEndpoints.LastError ?? ""));
                        Environment.ExitCode = ok ? 0 : 1;
                        break;
                    }

                    case "--fx-effects":
                    {
                        // --fx-effects=off / on ：关闭/打开输出端点的「系统音频增强」
                        // 可带设备名过滤：--fx-effects=on 花再  （只动名字里含"花再"的端点）
                        // 不带过滤则作用于全部真实端点，并自动跳过 FxSound 自己的虚拟设备。
                        string mode = Value(args[0]).ToLowerInvariant();
                        if (mode != "on" && mode != "off") { Out("用法: --fx-effects=off | --fx-effects=on [设备名片段]"); break; }
                        bool en = mode == "on";
                        string filter = args.Length > 1 ? args[1].Trim() : "";
                        int okN = 0, failN = 0, skipN = 0;
                        foreach (var d in AudioEndpoints.Outputs())
                        {
                            if (d.Name.IndexOf("FxSound Audio Enhancer", StringComparison.OrdinalIgnoreCase) >= 0)
                            { skipN++; continue; }
                            if (filter.Length > 0 && d.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                            { skipN++; continue; }
                            bool ok = AudioEndpoints.SetEndpointEffectsEnabled(d.Id, en);
                            Out((ok ? "  已设 " : "  失败 ") + d.Name + " → 系统增强=" + (en ? "开" : "关") +
                                (ok ? "" : "   " + AudioEndpoints.LastError));
                            if (ok) okN++; else failN++;
                        }
                        Out("结果: 成功 " + okN + " 个, 失败 " + failN + " 个, 跳过(FxSound 虚拟设备) " + skipN + " 个");
                        break;
                    }

                    case "--set-output":
                    case "--default-name":
                    {
                        // --default-name=render|capture   只打印默认设备名（主程序用它读"真实状态"）
                        string which = Value(args[0]).Trim().ToLowerInvariant();
                        var fl = which == "capture" ? EDataFlow.eCapture : EDataFlow.eRender;
                        string nm = AudioEndpoints.GetDefaultName(fl);
                        Out(nm ?? "");
                        Environment.ExitCode = string.IsNullOrEmpty(nm) ? 1 : 0;
                        break;
                    }

                    case "--set-mic":
                    {
                        string name = Value(args[0]);
                        if (string.IsNullOrEmpty(name)) { Out("缺少设备名"); break; }
                        var flow = cmd == "--set-output" ? EDataFlow.eRender : EDataFlow.eCapture;
                        Out("切换前: " + AudioEndpoints.DescribeDefaults(flow));
                        bool ok = AudioEndpoints.SetDefaultByNameRetry(flow, name, true, 2, 400);
                        Out((ok ? "已生效 → " : "★ 没生效 → ") + name +
                            (string.IsNullOrEmpty(AudioEndpoints.LastError) ? "" : "   LastError=" + AudioEndpoints.LastError));
                        Out("切换后: " + AudioEndpoints.GetDefaultName(flow));
                        Out("角色明细: " + AudioEndpoints.DescribeDefaults(flow));
                        // 以前这里不设退出码 → 主程序永远看到"退出码 0"就记成功（日志撒谎的根源之一）
                        Out("结果: " + (ok ? "成功" : "失败"));
                        Environment.ExitCode = ok ? 0 : 1;
                        break;
                    }

                    case "--fx-preset":
                    {
                        string name = Value(args[0]);
                        string exe = FxSound.LocateExe("");
                        Out("FxSound: " + exe);
                        Out(FxSound.SetPreset(exe, name) ?? ("已切换预设 → " + name));
                        Out("  实际执行: " + FxSound.LastCommand);
                        System.Threading.Thread.Sleep(600);
                        FxSound.RefreshStatus(exe);
                        Out("现在预设 = " + FxSound.GetStatus(exe, false).CurrentPreset);
                        break;
                    }

                    case "--fx-output":
                    {
                        string name = Value(args[0]);
                        string exe = FxSound.LocateExe("");
                        Out("切换 FxSound 输出设备 → " + name);
                        Out(FxSound.SetOutputDevice(exe, name) ?? "已发送命令");
                        System.Threading.Thread.Sleep(800);
                        FxSound.RefreshStatus(exe);
                        Out("现在 FxSound 输出 = " + FxSound.GetStatus(exe, false).OutputDevice);
                        break;
                    }

                    default:
                        Out("未知参数: " + args[0] + "（用 --help 看用法）");
                        break;
                }
            }
            catch (Exception ex)
            {
                Out("出错: " + ex);
            }
            Out("");
            Out("(本输出同时保存到 " + string.Join(" 和 ", Paths().ToArray()) + ")");
        }

        private static string Value(string arg)
        {
            int i = arg.IndexOf('=');
            return i < 0 ? "" : arg.Substring(i + 1).Trim('"', ' ');
        }

        private static void DumpDevices()
        {
            var outs = AudioEndpoints.Outputs();
            string errOut = AudioEndpoints.LastError;
            var ins = AudioEndpoints.Inputs();
            string errIn = AudioEndpoints.LastError;
            Out("输出设备 (" + outs.Count + "):");
            foreach (var e in outs) Out("  " + e.Name);
            if (outs.Count == 0 && errOut != "") Out("  [!] 枚举错误: " + errOut);
            Out("麦克风 (" + ins.Count + "):");
            foreach (var e in ins) Out("  " + e.Name);
            if (ins.Count == 0 && errIn != "") Out("  [!] 枚举错误: " + errIn);
        }

        private static void SelfTest()
        {
            Out("== 写文件测试 ==");
            foreach (string dir in new[] { Path.GetTempPath(), Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName) })
            {
                try
                {
                    string f = Path.Combine(dir, "AudioMon3tr.writetest.txt");
                    File.AppendAllText(f, "ok " + DateTime.Now + "\r\n");
                    Out("  OK   " + f);
                }
                catch (Exception ex)
                {
                    Out("  FAIL " + dir + " → " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            Out("== 音频端点枚举 ==");
            var outs = AudioEndpoints.Outputs();
            Out("  输出 " + outs.Count + " 个" + (AudioEndpoints.LastError == "" ? "" : "  错误: " + AudioEndpoints.LastError));
            foreach (var e in outs) Out("    " + e.Name + "    " + e.Id);
            var ins = AudioEndpoints.Inputs();
            Out("  麦克风 " + ins.Count + " 个" + (AudioEndpoints.LastError == "" ? "" : "  错误: " + AudioEndpoints.LastError));
            foreach (var e in ins) Out("    " + e.Name + "    " + e.Id);

            Out("== 配置文件检测 ==");
            string appDir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
            string cfg = Path.Combine(appDir, "audiomon3tr.txt");
            string legacy = Path.GetFullPath(Path.Combine(appDir, "..", "config.txt"));
            Out("  自己的配置: " + cfg + "  存在=" + File.Exists(cfg));
            Out("  旧版配置:   " + legacy + "  存在=" + File.Exists(legacy));
            if (File.Exists(legacy))
            {
                var items = new List<HotkeyItem>();
                Config.Load(legacy, items, new AppSettings());
                Out("  旧配置可解析 " + items.Count + " 条:");
                foreach (var it in items) Out("    " + it.Type + " | " + it.Hotkey + " | " + it.Label + " | " + it.Device);
            }
        }

        private static void DumpSuggest()
        {
            var outs = AudioEndpoints.Outputs();
            var ins = AudioEndpoints.Inputs();
            Out("自动配对建议（按名字相似度）：");
            foreach (var o in outs)
            {
                string best = "";
                int bestScore = 0;
                foreach (var i in ins)
                {
                    int sc = DeviceMatch.Score(o.Name, i.Name);
                    if (sc > bestScore) { bestScore = sc; best = i.Name; }
                }
                Out("  " + o.Name + "  →  " + (bestScore >= 4 ? best + "  (匹配度 " + bestScore + ")" : "(没找到相似的)"));
            }
        }

        private static void DumpFx()
        {
            string exe = FxSound.LocateExe("");
            var st = FxSound.GetStatus(exe, true);
            Out(st.Describe());
            Out("status.json: " + (st.HasStatusJson ? "有" : "无") + "   " + FxSound.StatusFile);
            Out("FxSound 输出设备列表:");
            foreach (string d in st.OutputDevices)
                Out("  " + (string.Equals(d, st.OutputDevice, StringComparison.OrdinalIgnoreCase) ? "→ " : "  ") + d);
            Out("预设列表:");
            foreach (var p in st.Presets)
                Out("  " + (p.Factory ? "[内置] " : "[我的] ") + p.Name);
        }

        private static string SetFx(bool on)
        {
            string exe = FxSound.LocateExe("");
            string err = FxSound.SetPower(exe, on);
            if (err != null) return "FxSound 开关失败: " + err;
            Thread.Sleep(600);
            var st = FxSound.GetStatus(exe, true);
            return "FxSound 目标状态 " + (on ? "开" : "关") + "；现在电源=" +
                   (st.Power.HasValue ? (st.Power.Value ? "开" : "关") : "未知") + "，运行中=" + st.Running;
        }
    }

    internal static class NativeMethods
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
