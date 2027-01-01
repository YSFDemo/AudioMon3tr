using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace AudioMon3tr
{
    public class FxPreset
    {
        public string Name = "";
        public bool Factory;
        public string File = "";
        public override string ToString() { return Factory ? Name + "   (内置)" : Name; }
    }

    public class FxStatus
    {
        public bool Running;
        public string Version = "";
        public string ExePath = "";
        public bool SupportsPowerCli;
        public bool SupportsOutputCli;
        public bool? Power;             // 电源状态（null = 未知）
        public string CurrentPreset = "";
        public string OutputDevice = "";     // FxSound 正在处理的输出设备
        public List<string> OutputDevices = new List<string>();   // FxSound 认得的输出设备列表
        public List<FxPreset> Presets = new List<FxPreset>();     // 来自 status.json 的权威预设列表
        public bool HasStatusJson;
        public string Note = "";

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("运行状态：" + (Running ? "正在运行" : "未运行（触发时会自动启动）") +
                          "      电源：" + (Power.HasValue ? (Power.Value ? "开启" : "关闭") : "未知") +
                          "      版本：" + (string.IsNullOrEmpty(Version) ? "未找到" : Version));
            sb.AppendLine("当前预设：" + (string.IsNullOrEmpty(CurrentPreset) ? "未知" : CurrentPreset));
            sb.AppendLine("FxSound 输出设备：" + (string.IsNullOrEmpty(OutputDevice) ? "未知（FxSound 未运行时读不到）" : OutputDevice));
            sb.AppendLine("命令行支持：--power " + (SupportsPowerCli ? "√" : "×") +
                          "   --preset √   --output " + (SupportsOutputCli ? "√" : "×") +
                          "   --status " + (HasStatusJson ? "√" : "×"));
            sb.Append("程序路径：" + (string.IsNullOrEmpty(ExePath) ? "未找到（请在「设置」里指定）" : ExePath));
            return sb.ToString();
        }
    }

    /// <summary>FxSound 控制：读预设列表、读状态、开关电源、切预设（1.2.11+ 支持官方命令行）。</summary>
    public static class FxSound
    {
        public const string DefaultExe = @"C:\Program Files\FxSound LLC\FxSound\FxSound.exe";

        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

        private static readonly Dictionary<string, bool> _cliCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>最近一次实际执行的 FxSound 命令行（诊断用）。</summary>
        public static string LastCommand = "";

        // ---------------- 路径 ----------------
        public static string LocateExe(string configured)
        {
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;
            if (File.Exists(DefaultExe)) return DefaultExe;
            foreach (string root in new[] { @"C:\Program Files", @"C:\Program Files (x86)" })
            {
                try
                {
                    foreach (string d in Directory.GetDirectories(root, "FxSound*"))
                    {
                        string p = Path.Combine(d, "FxSound", "FxSound.exe");
                        if (File.Exists(p)) return p;
                        p = Path.Combine(d, "FxSound.exe");
                        if (File.Exists(p)) return p;
                    }
                }
                catch { }
            }
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\FxSound"))
                {
                    if (k != null)
                    {
                        string loc = k.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrEmpty(loc))
                        {
                            string p = Path.Combine(loc.TrimEnd('\\'), "FxSound.exe");
                            if (File.Exists(p)) return p;
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        public static string PresetFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FxSound", "Presets"); }
        }

        public static string SettingsFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FxSound", "FxSound.settings"); }
        }

        public static string StatusFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FxSound", "status.json"); }
        }

        // ---------------- 进程 / 能力 ----------------
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder text, int count);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

        /// <summary>FxSound 的主窗口现在是不是露在外面（标题 FxSound 的 JUCE 窗口）。</summary>
        public static bool IsMainWindowVisible()
        {
            try
            {
                var found = new bool[1];
                EnumWindows((h, l) =>
                {
                    var cls = new StringBuilder(256);
                    GetClassName(h, cls, 256);
                    if (cls.ToString().StartsWith("JUCE_", StringComparison.OrdinalIgnoreCase) && IsWindowVisible(h))
                    {
                        var t = new StringBuilder(256);
                        GetWindowText(h, t, 256);
                        if (t.ToString() == "FxSound") { found[0] = true; return false; }
                    }
                    return true;
                }, IntPtr.Zero);
                return found[0];
            }
            catch { return false; }
        }

        /// <summary>把 FxSound 的主窗口收回托盘（只改可见性，不动它的工作状态）。</summary>
        public static bool HideMainWindow(string configuredExe)
        {
            try
            {
                if (!IsMainWindowVisible()) return false;      // 先做最便宜的判断：窗口没露头就直接走人
                if (!IsRunning()) return false;
                string exe = LocateExe(configuredExe);
                if (string.IsNullOrEmpty(exe)) return false;
                Log.Write("把 FxSound 的主窗口收回托盘");
                RunCli(exe, new[] { "--run_minimized" }, true);
                return true;
            }
            catch { return false; }
        }

        /// <summary>给"开机后盯窗口"用的轻量版：只枚举窗口，不做进程判断。</summary>
        public static bool HideMainWindowQuiet(string configuredExe)
        {
            try
            {
                if (!IsMainWindowVisible()) return false;
                string exe = LocateExe(configuredExe);
                if (string.IsNullOrEmpty(exe)) return false;
                Log.Write("把 FxSound 的主窗口收回托盘");
                RunCli(exe, new[] { "--run_minimized" }, true);
                return true;
            }
            catch { return false; }
        }

        private static bool _runningCheckedLogged;

        // 2026-12-13：IsRunning 在"没运行"时要走 4 条兜底（进程枚举 + EnumWindows + 打开 exe），
        // 实测 31ms；守护每 15 秒调一次就是白白吃掉 UI 线程 2% —— 加 3 秒结果缓存。
        private static long _lastCheckAt = long.MinValue;
        private static bool _lastCheckResult;

        public static bool IsRunning()
        {
            long now = Environment.TickCount64;
            if (_lastCheckAt != long.MinValue && now - _lastCheckAt < 3000) return _lastCheckResult;
            bool r = IsRunningCore();
            _lastCheckResult = r;
            System.Threading.Interlocked.Exchange(ref _lastCheckAt, Environment.TickCount64);
            return r;
        }

        private static bool IsRunningCore()
        {
            // 1) 常规：进程枚举
            try { if (Process.GetProcessesByName("FxSound").Length > 0) return true; }
            catch (Exception ex) { Log.Write("IsRunning: 进程枚举失败 - " + ex.GetType().Name); }

            // 2) 兜底：找 FxSound 的窗口（有些受限环境里看不到别的进程，但窗口还能枚举）
            try { if (FindWindow(null, "FxSound") != IntPtr.Zero) { LogRunning("窗口标题命中"); return true; } }
            catch { }

            // 3) 兜底：找它以 FXSOUND_ 开头的窗口类（它的热键隐藏窗口就是这个类名）
            try
            {
                bool found = false;
                EnumWindows((h, l) =>
                {
                    var sb = new StringBuilder(256);
                    GetClassName(h, sb, 256);
                    if (sb.ToString().StartsWith("FXSOUND_", StringComparison.OrdinalIgnoreCase)) { found = true; return false; }
                    return true;
                }, IntPtr.Zero);
                if (found) { LogRunning("窗口类命中"); return true; }
            }
            catch { }

            // 4) 兜底：exe 文件被占用（正在运行的 exe 没法以写方式独占打开）
            try
            {
                string exe = LocateExe("");
                if (!string.IsNullOrEmpty(exe))
                {
                    using (var fs = new FileStream(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
            }
            catch (IOException) { LogRunning("exe 被占用命中"); return true; }
            catch { }

            if (!_runningCheckedLogged) { Log.Write("IsRunning: 判定为未运行"); _runningCheckedLogged = true; }
            return false;
        }

        private static void LogRunning(string how)
        {
            if (!_runningCheckedLogged)
            {
                Log.Write("IsRunning: 通过「" + how + "」判定为正在运行");
                _runningCheckedLogged = true;
            }
        }

        public static string GetVersion(string exe)
        {
            try { return File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion : ""; }
            catch { return ""; }
        }

        /// <summary>探测安装的 FxSound 是否认识某个命令行参数（1.1.x 只有 --preset，1.2.11+ 才有 --power/--status）。</summary>
        public static bool CliSupported(string exe, string arg)
        {
            string key = exe + "|" + arg;
            bool cached;
            if (_cliCache.TryGetValue(key, out cached)) return cached;
            bool ok = false;
            try
            {
                if (File.Exists(exe))
                {
                    byte[] bytes = File.ReadAllBytes(exe);
                    byte[] needle = Encoding.ASCII.GetBytes(arg);
                    ok = IndexOf(bytes, needle) >= 0;
                }
            }
            catch { }
            _cliCache[key] = ok;
            return ok;
        }

        private static int IndexOf(byte[] haystack, byte[] needle)
        {
            if (needle.Length == 0 || haystack.Length < needle.Length) return -1;
            int last = haystack.Length - needle.Length;
            for (int i = 0; i <= last; i++)
            {
                if (haystack[i] != needle[0]) continue;
                int j = 1;
                while (j < needle.Length && haystack[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        // ---------------- 预设列表 ----------------
        public static List<FxPreset> GetPresets(string exe)
        {
            var list = new List<FxPreset>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(exe))
            {
                string dir = Path.Combine(Path.GetDirectoryName(exe) ?? "", "Factsoft");
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir, "*.fac"))
                    {
                        string name = ReadFacName(f);
                        if (string.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(f);
                        if (seen.Add(name)) list.Add(new FxPreset { Name = name, Factory = true, File = f });
                    }
                }
            }
            if (Directory.Exists(PresetFolder))
            {
                foreach (string f in Directory.GetFiles(PresetFolder, "*.fac"))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (seen.Add(name)) list.Add(new FxPreset { Name = name, Factory = false, File = f });
                }
            }
            return list;
        }

        /// <summary>.fac 第 3 行是预设名。</summary>
        private static string ReadFacName(string file)
        {
            try
            {
                string[] lines = File.ReadAllLines(file);
                if (lines.Length >= 3)
                {
                    string n = lines[2].Trim();
                    if (n.Length > 0 && n.Length < 80) return n;
                }
            }
            catch { }
            return "";
        }

        // ---------------- 状态 ----------------
        public static string ReadCurrentPresetFromSettings()
        {
            string v = ReadSettingValue("preset");
            return v ?? "";
        }

        public static bool? ReadPowerFromSettings()
        {
            string v = ReadSettingValue("power");
            if (v == null) return null;
            return v.Trim() == "1" || string.Equals(v.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }

        public static string ReadSettingValue(string name)
        {
            try
            {
                if (!File.Exists(SettingsFile)) return null;
                string text = File.ReadAllText(SettingsFile);
                string needle = "name=\"" + name + "\"";
                int i = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return null;
                int v = text.IndexOf("val=\"", i, StringComparison.OrdinalIgnoreCase);
                if (v < 0) return null;
                v += 5;
                int end = text.IndexOf('"', v);
                if (end < 0) return null;
                string raw = text.Substring(v, end - v);
                return System.Net.WebUtility.HtmlDecode(raw);
            }
            catch { return null; }
        }

        public static FxStatus GetStatus(string configuredExe, bool refreshViaCli)
        {
            var st = new FxStatus();
            string exe = LocateExe(configuredExe);
            st.ExePath = exe;
            st.Running = IsRunning();
            st.Version = GetVersion(exe);
            st.SupportsPowerCli = CliSupported(exe, "--power");
            st.SupportsOutputCli = CliSupported(exe, "--output");

            if (refreshViaCli && st.Running && CliSupported(exe, "--status"))
                RefreshStatus(exe);

            bool? power = null;
            string preset = null;
            string output = null;
            if (File.Exists(StatusFile))
            {
                try
                {
                    using (var doc = JsonDocument.Parse(File.ReadAllText(StatusFile)))
                    {
                        Walk(doc.RootElement, ref power, ref preset, ref output);
                        ParseStatusLists(doc.RootElement, st);
                    }
                    st.HasStatusJson = true;
                }
                catch { }
            }
            if (power == null) power = ReadPowerFromStatus();
            if (string.IsNullOrEmpty(preset)) preset = ReadSelectedPresetFromStatus();
            // 注意：电源/预设一律以 FxSound.settings 为准 —— FxSound 状态一变就写它；
            // 而 status.json 只有调用过 --status 才会更新，mtime 新但内容可能是旧的（踩过坑）。
            bool? fromSettings = ReadPowerFromSettings();
            if (fromSettings.HasValue) power = fromSettings;
            string presetFromSettings = ReadCurrentPresetFromSettings();
            if (!string.IsNullOrEmpty(presetFromSettings)) preset = presetFromSettings;

            st.Power = power;
            st.CurrentPreset = preset ?? "";
            st.OutputDevice = output ?? "";
            if (st.Presets.Count == 0)
                st.Presets = GetPresets(exe);
            if (!st.Running) st.Note = "FxSound 未运行（触发时会自动启动）";
            return st;
        }

        private static bool? ReadPowerFromStatus()
        {
            try
            {
                if (!File.Exists(StatusFile)) return null;
                using (var doc = JsonDocument.Parse(File.ReadAllText(StatusFile)))
                {
                    JsonElement p;
                    if (doc.RootElement.TryGetProperty("power", out p))
                    {
                        if (p.ValueKind == JsonValueKind.True) return true;
                        if (p.ValueKind == JsonValueKind.False) return false;
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>翻转 FxSound 开关（按当前已知状态取反，再交给 SetPower 执行）。</summary>
        public static string TogglePower(string configuredExe)
        {
            bool? cur = ReadPowerFromSettings();
            bool target = !(cur ?? false);
            return SetPower(configuredExe, target);
        }

        /// <summary>当前电源状态（读文件，可能滞后几秒；仅用于界面显示/判断方向）。</summary>
        public static bool? PowerFromFile()
        {
            return ReadPowerFromSettings();
        }

        /// <summary>
        /// 取「实时」电源状态。注意：FxSound.settings 是 FxSound 自己隔几秒才刷盘的（实测延迟约 3 秒），
        /// 所以凡是需要判断当前开关的地方，都必须走 --status 拿 JSON 里的实时值。
        /// </summary>
        public static bool? GetLivePower(string exe)
        {
            try
            {
                if (!SuppressSpawn && IsRunning() && CliSupported(exe, "--status"))
                {
                    RefreshStatus(exe);
                    bool? p = ReadPowerFromStatus();
                    if (p.HasValue) return p;
                }
            }
            catch { }
            return ReadPowerFromSettings();
        }

        private static string ReadSelectedPresetFromStatus()
        {
            try
            {
                if (!File.Exists(StatusFile)) return null;
                using (var doc = JsonDocument.Parse(File.ReadAllText(StatusFile)))
                {
                    JsonElement p;
                    if (doc.RootElement.TryGetProperty("selected_preset", out p) && p.ValueKind == JsonValueKind.String)
                        return p.GetString();
                }
            }
            catch { }
            return null;
        }

        /// <summary>从 status.json 里取预设列表 / 输出设备列表（比翻 .fac 文件更准）。</summary>
        private static void ParseStatusLists(JsonElement root, FxStatus st)
        {
            JsonElement presetsEl;
            if (root.TryGetProperty("presets", out presetsEl))
            {
                JsonElement bi;
                if (presetsEl.TryGetProperty("built_in", out bi))
                    AddPresets(bi, true, st.Presets);
                JsonElement ud;
                if (presetsEl.TryGetProperty("user_defined", out ud))
                    AddPresets(ud, false, st.Presets);
            }
            JsonElement od;
            if (root.TryGetProperty("output_devices", out od) && od.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in od.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String)
                    {
                        string n = e.GetString();
                        if (!string.IsNullOrEmpty(n)) st.OutputDevices.Add(n);
                    }
            }
        }

        private static void AddPresets(JsonElement arr, bool factory, List<FxPreset> into)
        {
            if (arr.ValueKind != JsonValueKind.Array) return;
            foreach (var e in arr.EnumerateArray())
            {
                JsonElement nm;
                if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("name", out nm) && nm.ValueKind == JsonValueKind.String)
                {
                    string name = nm.GetString();
                    if (string.IsNullOrEmpty(name)) continue;
                    bool exists = false;
                    foreach (var p in into)
                        if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                    if (!exists) into.Add(new FxPreset { Name = name, Factory = factory });
                }
            }
        }

        private static void Walk(JsonElement e, ref bool? power, ref string preset, ref string output)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject())
                    {
                        string n = p.Name.ToLowerInvariant();
                        if (power == null && n == "power")
                        {
                            if (p.Value.ValueKind == JsonValueKind.True) power = true;
                            else if (p.Value.ValueKind == JsonValueKind.False) power = false;
                            else if (p.Value.ValueKind == JsonValueKind.Number) power = p.Value.GetInt32() != 0;
                            else if (p.Value.ValueKind == JsonValueKind.String) power = p.Value.GetString() == "1" || string.Equals(p.Value.GetString(), "on", StringComparison.OrdinalIgnoreCase);
                        }
                        else if (preset == null && (n == "preset" || n == "current_preset" || n == "preset_name" || n == "selected_preset") && p.Value.ValueKind == JsonValueKind.String)
                            preset = p.Value.GetString();
                        else if (output == null && (n == "output_device" || n == "output_device_name" || n == "selected_output") && p.Value.ValueKind == JsonValueKind.String)
                            output = p.Value.GetString();
                        if (power != null && preset != null && output != null) return;
                        Walk(p.Value, ref power, ref preset, ref output);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var c in e.EnumerateArray()) Walk(c, ref power, ref preset, ref output);
                    break;
            }
        }

        /// <summary>让 FxSound 把当前状态写成 status.json（1.2.11+ 才有）。</summary>
        public static void RefreshStatus(string exe)
        {
            if (SuppressSpawn) return;          // 关掉状态：别 spawn，免得把 FxSound 又拉起来
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return;
            if (!CliSupported(exe, "--status")) return;
            DateTime before = File.Exists(StatusFile) ? File.GetLastWriteTimeUtc(StatusFile) : DateTime.MinValue;
            RunCli(exe, new[] { "--status" }, false);
            for (int i = 0; i < 25; i++)   // 最多等 2.5 秒
            {
                System.Threading.Thread.Sleep(100);
                if (File.Exists(StatusFile) && File.GetLastWriteTimeUtc(StatusFile) > before) return;
            }
        }

        /// <summary>老版本没有 --power 时的回退：按 FxSound 自己配置的开关热键（默认 Ctrl+Shift+Q）。</summary>
        public static string SendToggleHotkey()
        {
            int mods, vk;
            if (!ReadToggleHotkey(out mods, out vk))
                return "读不到 FxSound 的开关热键";
            if (!HotkeysEnabled())
                return "FxSound 设置里「键盘快捷键」被关掉了，没法用热键切换（建议在 FxSound 设置里打开）";

            const byte VK_CONTROL = 0x11, VK_MENU = 0x12, VK_SHIFT = 0x10, VK_LWIN = 0x5B;
            var down = new List<byte>();
            if ((mods & 0x02) != 0) down.Add(VK_CONTROL);
            if ((mods & 0x01) != 0) down.Add(VK_MENU);
            if ((mods & 0x04) != 0) down.Add(VK_SHIFT);
            if ((mods & 0x08) != 0) down.Add(VK_LWIN);
            foreach (byte m in down) keybd_event(m, 0, 0, UIntPtr.Zero);
            keybd_event((byte)vk, 0, 0, UIntPtr.Zero);
            keybd_event((byte)vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            for (int i = down.Count - 1; i >= 0; i--) keybd_event(down[i], 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            return null;
        }

        private static bool HotkeysEnabled()
        {
            string v = ReadProgramDataSetting("hotkeys");
            return v == null || v.Trim() == "1";
        }

        /// <summary>从 C:\ProgramData\FxSound\FxSound.settings 读开关热键：高 16 位是修饰键，低 8 位是虚拟键码。</summary>
        public static bool ReadToggleHotkey(out int modifiers, out int vk)
        {
            modifiers = 0; vk = 0;
            string raw = ReadProgramDataSetting("cmd_on_off");
            int val;
            if (raw == null || !int.TryParse(raw.Trim(), out val)) return false;
            modifiers = (val >> 16) & 0xFF;
            vk = val & 0xFF;
            return vk != 0;
        }

        private static string ReadProgramDataSetting(string name)
        {
            try
            {
                string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                           "FxSound", "FxSound.settings");
                if (!File.Exists(file)) return null;
                string text = File.ReadAllText(file);
                string needle = "name=\"" + name + "\"";
                int i = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return null;
                int v = text.IndexOf("val=\"", i, StringComparison.OrdinalIgnoreCase);
                if (v < 0) return null;
                v += 5;
                int end = text.IndexOf('"', v);
                if (end < 0) return null;
                return text.Substring(v, end - v);
            }
            catch { return null; }
        }

        // ---------------- 随系统启动 / 启动时最小化 ----------------
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "FxSound";

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                    return k != null && k.GetValue(RunValueName) != null;
            }
            catch { return false; }
        }

        /// <summary>让 FxSound 跟 Windows 一起启动（并让它启动时缩在托盘，不弹主窗口）。</summary>
        // 公共启动文件夹里的快捷方式（FxSound 安装时放这里的，比 Run 键更容易漏）
        private static string CommonStartupLnk()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "FxSound.lnk");
        }

        private static string AutoStartBackupDir()
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioMon3tr");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }

        /// <summary>处理"启动文件夹快捷方式"这种自启方式（FxSound 就是用它）。</summary>
        private static void SetStartupShortcut(bool on)
        {
            try
            {
                string lnk = CommonStartupLnk();
                string bak = Path.Combine(AutoStartBackupDir(), "FxSound.lnk.disabled");
                if (on)
                {
                    if (!File.Exists(lnk) && File.Exists(bak)) File.Copy(bak, lnk, true);
                }
                else
                {
                    if (File.Exists(lnk))
                    {
                        try { File.Copy(lnk, bak, true); } catch { }
                        try { File.Delete(lnk); }
                        catch (Exception ex) { Log.Write("删除 FxSound 启动快捷方式失败（需要管理员）: " + ex.Message); }
                    }
                }
            }
            catch (Exception ex) { Log.Write("处理 FxSound 启动快捷方式异常: " + ex.Message); }
        }

        public static void SetAutoStart(bool on)
        {
            SetStartupShortcut(on);
            string exe = LocateExe("");
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (k == null) return;
                    if (on && !string.IsNullOrEmpty(exe))
                        // 带上官方的 --run_minimized：开机只在托盘待命，不弹窗口
                        k.SetValue(RunValueName, "\"" + exe + "\" --run_minimized");
                    else if (k.GetValue(RunValueName) != null)
                        k.DeleteValue(RunValueName, false);
                }
            }
            catch { }
            // 顺便把它自己配置里的「启动最小化」「关掉提示气泡」也打开（只在开启时动）
            if (on)
            {
                SetRunMinimized(true);
                SetHideNotifications(true);
                // 关掉它的「自动跟随系统默认设备」：否则系统默认一旦变成它自己，它就去跟随自己 → 音频回路 → CPU 飙满
                SetDisableAutoSwitchOutput(true);
            }
        }

        /// <summary>FxSound 自己的「启动时最小化」开关（写在它的配置文件里，下次它启动时生效）。</summary>
        public static bool GetRunMinimized()
        {
            string v = ReadSettingValue("run_minimized");
            return v == null || v.Trim() == "1";
        }

        /// <summary>直接改 FxSound 配置文件里的某个 VALUE（没有就新增）。</summary>
        private static void SetXmlValue(string name, string val)
        {
            try
            {
                if (!File.Exists(SettingsFile)) return;
                string text = File.ReadAllText(SettingsFile);
                string key = "name=\"" + name + "\"";
                int i = text.IndexOf(key, StringComparison.OrdinalIgnoreCase);
                if (i >= 0)
                {
                    int v = text.IndexOf("val=\"", i, StringComparison.Ordinal);
                    if (v > 0)
                    {
                        v += 5;
                        int end = text.IndexOf('"', v);
                        if (end > v)
                        {
                            text = text.Substring(0, v) + val + text.Substring(end);
                            File.WriteAllText(SettingsFile, text, new UTF8Encoding(false));
                            Log.Write("已把 FxSound 的 " + name + " 设为 " + val);
                            return;
                        }
                    }
                }
                text = text.Replace("</PROPERTIES>",
                    "  <VALUE name=\"" + name + "\" val=\"" + val + "\"/>\r\n</PROPERTIES>");
                File.WriteAllText(SettingsFile, text, new UTF8Encoding(false));
                Log.Write("已把 FxSound 的 " + name + " 设为 " + val + "（新增条目）");
            }
            catch (Exception ex) { Log.Write("写 FxSound " + name + " 失败: " + ex.Message); }
        }

        public static void SetRunMinimized(bool on) { SetXmlValue("run_minimized", on ? "1" : "0"); }

        public static void SetHideNotifications(bool on) { SetXmlValue("hide_notifications", on ? "1" : "0"); }

        public static void SetDisableAutoSwitchOutput(bool on) { SetXmlValue("disable_auto_switch_output", on ? "1" : "0"); }

        // ---------------- 动作 ----------------
        public static bool Start(string exe, bool minimized)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
            var args = new List<string>();
            if (minimized) args.Add("--run_minimized");
            return RunCli(exe, args, true);
        }

        /// <summary>
        /// 开关 FxSound。返回 null=成功, 否则返回错误说明。
        /// 优先用 FxSound「自带的开关热键」：不启动任何子进程、不依赖它的进程间通道，实测最稳。
        /// 只有热键不可用时才退回官方 --power 命令行。
        /// </summary>
        /// <summary>
        /// 关闭 FxSound 之后把它进程退掉。
        /// 实测：FxSound 处于"关着但进程还在"的状态会干三件坏事——
        ///   1) 系统音量被它反复重置成 100%（用户刚调好就变最大声）；
        ///   2) 系统默认设备在真实设备和它的虚拟设备之间来回跳；
        ///   3) 进程退出时默认设备还会卡死在它的虚拟设备上（可能直接没声音）。
        /// 所以关掉就等于退出；下次要用（切到带 FxSound 开 的项）会自动重新拉起。
        /// </summary>
        public static bool ExitProcess()
        {
            try
            {
                int n = 0;
                foreach (var p in Process.GetProcessesByName("FxSound"))
                {
                    try { p.Kill(); n++; } catch { }
                    try { p.WaitForExit(2000); } catch { }
                }
                if (n > 0) Log.Write("已退出 FxSound 进程 " + n + " 个（避免它把音量顶到最大、抢占默认设备）");
                return n > 0;
            }
            catch (Exception ex) { Log.Write("退出 FxSound 失败: " + ex.Message); return false; }
        }

        public static string SetPower(string configuredExe, bool on)
        {
            LastActionUtc = DateTime.UtcNow;
            LastPowerChanged = false;
            string exe = LocateExe(configuredExe);
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return "找不到 FxSound.exe，请在「设置」里填路径";

            if (on) SuppressSpawn = false;      // 要开它了，恢复正常的 spawn 行为

            if (!IsRunning())
            {
                if (!on)
                {
                    // 本来就没运行，又要"关"——那就是关着了，别多此一举去启动它
                    LastPowerChanged = false;
                    return null;
                }
                // 没在运行：只能用命令行把它拉起来（顺便指定开关状态）
                if (CliSupported(exe, "--power"))
                {
                    if (!RunCli(exe, new[] { "--power=" + (on ? "1" : "0") }, true)) return "启动 FxSound 失败";
                    System.Threading.Thread.Sleep(1500);
                    bool? started = ReadPowerFromSettings();
                    if (started.HasValue && started.Value == on) { LastPowerChanged = true; return null; }
                    if (LastDelivered) return null;
                    return "启动 FxSound 没有响应";
                }
                if (!Start(exe, true)) return "启动 FxSound 失败";
                System.Threading.Thread.Sleep(2500);
            }

            // 已经是要的状态就不用动。
            // 注意：往"关"的方向不要用 GetLivePower（它会 spawn 一个 FxSound，音频端点重建会卡一下），
            // 读配置文件就够了（虽然有约 3 秒延迟，但关这条路上够用）。
            // 唯一的例外必须查实时值：文件说"关着"、进程却还在、而系统默认设备正好是它的虚拟设备
            // —— 这是"关着但进程还在"的作妖状态，文件不可信，照它跳过就会一直切不动。
            bool? cur = on ? (GetLivePower(exe) ?? ReadPowerFromSettings()) : ReadPowerFromSettings();
            if (!on && cur.HasValue && !cur.Value && IsRunning() && IsOwnDefaultDevice())
            {
                bool? live = GetLivePower(exe);
                if (live.HasValue) cur = live;
            }
            if (cur.HasValue && cur.Value == on) return null;

            // 首选：自带开关热键（真·切换）
            string hkErr = SendToggleHotkey();
            if (hkErr == null)
            {
                // 用 --status 拿实时状态确认（配置文件有约 3 秒延迟，等它太慢）
                for (int i = 0; i < 8; i++)
                {
                    System.Threading.Thread.Sleep(400);
                    bool? now = on ? GetLivePower(exe) : OffConfirmed();
                    if (now.HasValue && now.Value == on) { LastPowerChanged = true; return null; }
                }
            }

            // 兜底：官方命令行（同样带 --run_minimized，别把它的窗口叫出来）
            if (CliSupported(exe, "--power"))
            {
                RunCli(exe, new[] { "--power=" + (on ? "1" : "0"), "--run_minimized" }, true);
                for (int i = 0; i < 8; i++)
                {
                    System.Threading.Thread.Sleep(400);
                    bool? now = on ? GetLivePower(exe) : OffConfirmed();
                    if (now.HasValue && now.Value == on) { LastPowerChanged = true; return null; }
                }
            }

            if (!on && LastPowerChanged && AppSettings_ExitWhenOff())
            {
                ExitProcess();
                SuppressSpawn = true;           // 关掉之后别再 spawn 它
            }

            if (hkErr != null && CliSupported(exe, "--power") && !LastDelivered)
                return "FxSound 没有响应：" + hkErr;
            return "FxSound 状态没能切换过来（看它是不是弹了错误框）";
        }

        public static string SetPreset(string configuredExe, string presetName)
        {
            LastActionUtc = DateTime.UtcNow;
            if (string.IsNullOrEmpty(presetName)) return "预设名为空";
            string exe = LocateExe(configuredExe);
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return "找不到 FxSound.exe，请在「设置」里填路径";
            if (!CliSupported(exe, "--preset"))
                return "当前 FxSound 版本不支持命令行切预设（需要 1.2.10 以上）";
            if (!RunCli(exe, new[] { "--preset=" + Quote(presetName), "--run_minimized" }, true)) return "启动 FxSound 命令行失败";
            if (!LastDelivered) return "FxSound 没有响应（可能有弹窗挡住）——切预设失败";
            return null;
        }

        /// <summary>让 FxSound 把处理后的声音送到哪台设备（1.2.x 里系统默认设备被 FxSound 接管，切换靠这个）。</summary>
        /// <summary>系统默认输出现在是不是 FxSound 自己的虚拟设备。</summary>
        public static bool IsOwnDefaultDevice()
        {
            try { return IsOwnVirtualDevice(AudioEndpoints.GetDefaultName(EDataFlow.eRender)); }
            catch { return false; }
        }

        /// <summary>
        /// 判断「FxSound 确实已经关了」。
        /// 首选信号：系统默认设备离开了它的虚拟设备 —— 纯 Core Audio 读取，不 spawn、无延迟；
        /// 配置文件有约 3 秒延迟，只作兜底（实测光等文件要白等 3 秒，切一次音频慢到 4.7 秒）。
        /// 返回 false = 已确认关闭；null = 还判断不出来。
        /// </summary>
        private static bool? OffConfirmed()
        {
            if (!IsOwnDefaultDevice()) return false;
            bool? f = ReadPowerFromSettings();
            if (f.HasValue && !f.Value) return false;
            return null;
        }

        /// <summary>是不是 FxSound 自己的虚拟设备（把它设成输出会形成回路，CPU 会飙）。</summary>
        public static bool IsOwnVirtualDevice(string deviceName)
        {
            return !string.IsNullOrEmpty(deviceName) &&
                   deviceName.IndexOf("FxSound Audio Enhancer", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string SetOutputDevice(string configuredExe, string deviceName)
        {
            LastActionUtc = DateTime.UtcNow;
            if (string.IsNullOrEmpty(deviceName)) return "设备名为空";
            if (IsOwnVirtualDevice(deviceName))
                return "不能把 FxSound 自己的虚拟设备设成它的输出（会形成音频回路，CPU 会飙高）";
            string exe = LocateExe(configuredExe);
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return "找不到 FxSound.exe，请在「设置」里填路径";
            if (!CliSupported(exe, "--output"))
                return "当前 FxSound 版本不支持命令行切输出设备（需要 1.2.x）";
            if (!RunCli(exe, new[] { "--output=" + Quote(deviceName), "--run_minimized" }, true)) return "启动 FxSound 命令行失败";
            if (!LastDelivered) return "FxSound 没有响应（可能有弹窗挡住）——切输出设备失败";
            return null;
        }

        /// <summary>FxSound 命令行要求带空格的值用双引号包起来（--preset="Bass Booster"），这里交给参数引号处理。</summary>
        private static string Quote(string v)
        {
            return (v ?? "").Replace("\"", "");
        }

        /// <summary>最近一条命令是否真的送达到了正在运行的 FxSound（false = 它没响应/卡住了）。</summary>
        public static bool LastDelivered = true;

        /// <summary>最近一次 SetPower 是否真的改变了开关状态（本来就是目标状态时为 false）。</summary>
        public static bool LastPowerChanged;

        /// <summary>关掉 FxSound 时是否顺便退出它的进程（默认开；见 ExitProcess 的说明）。</summary>
        public static bool ExitWhenOff = true;

        /// <summary>
        /// true = 现在不要为了查状态去 spawn FxSound.exe。
        /// 为什么：每 spawn 一次 FxSound，音频端点就会重新初始化一次（声音会卡一下），
        /// 而且"关掉"之后再去 --status 会把它又拉起来（它关着的状态会作妖）。
        /// 关掉 FxSound 后把它置 true，下次真正要打开它时再清掉。
        /// </summary>
        public static bool SuppressSpawn = false;

        /// <summary>最近一次对 FxSound 做动作的时间（纠偏逻辑在这段时间内先别插手）。</summary>
        public static DateTime LastActionUtc = DateTime.MinValue;
        private static bool AppSettings_ExitWhenOff() { return ExitWhenOff; }

        /// <summary>执行 FxSound 命令行；没送达就自动重试几次（实测第一次容易卡，重试往往就通了）。</summary>
        private static bool RunCli(string exe, IEnumerable<string> args, bool background)
        {
            var list = new List<string>(args);
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                if (RunCliOnce(exe, list)) return true;
                Log.Write("FxSound 命令第 " + attempt + " 次没响应" + (attempt < 3 ? "，稍后重试…" : ""));
                if (attempt < 3) System.Threading.Thread.Sleep(700);
            }
            LastDelivered = false;
            LastCommand += "   → 重试 3 次都没响应";
            return true;
        }

        private static bool RunCliOnce(string exe, List<string> args)
        {
            LastDelivered = false;
            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    // 直接 CreateProcess + 重定向输出：既不继承调用方的控制台句柄（否则从控制台调用会被挂住），
                    // 也不走 ShellExecute（某些受限环境下会卡住）
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,   // 关键：GUI 程序没有控制台，不重定向的话子进程拿到的是无效句柄，FxSound 会卡住
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? ""
                };
                var sb = new StringBuilder();
                foreach (string a in args)
                {
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(QuoteArg(a));
                }
                psi.Arguments = sb.ToString();
                LastCommand = "\"" + exe + "\" " + sb.ToString();
                Log.Write("FxSound 命令: " + LastCommand);
                var p = Process.Start(psi);
                if (p == null) { LastCommand += "   → 启动失败"; return false; }
                // 异步把子进程输出抽干，避免管道写满卡住它；也避免自己在这里阻塞
                try
                {
                    p.OutputDataReceived += (s, e) => { };
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                }
                catch { }
                // 等它把命令转发给正在运行的 FxSound（正常几百毫秒就退出；转不过去也不能把我们卡死）
                bool done = false;
                try { done = p.WaitForExit(2500); } catch { }
                LastDelivered = done;
                LastCommand += done ? ("   → 退出码 " + p.ExitCode) : "   → 2.5 秒未响应";
                if (done)
                {
                    Log.Write("FxSound 命令结果: 退出码 " + p.ExitCode);
                }
                else
                {
                    // 没能转发给正在运行的实例、自己变成多余进程：如果还有别的实例在，收掉它别留垃圾
                    try
                    {
                        if (Process.GetProcessesByName("FxSound").Length > 1)
                        {
                            try { p.Kill(); Log.Write("已清理没响应的 FxSound 进程 " + p.Id); } catch { }
                        }
                    }
                    catch { }
                }
                return done;
            }
            catch { return false; }
        }

        /// <summary>带空格/引号的参数用双引号包起来（Windows 命令行规则）。</summary>
        private static string QuoteArg(string a)
        {
            if (a == null) return "\"\"";
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        /// <summary>模拟按下 FxSound 自身的开关热键（老版本回退方案）。</summary>
        public static void SendKeysRaw(byte[] vkSequence)
        {
            if (vkSequence == null) return;
            foreach (byte vk in vkSequence) keybd_event(vk, 0, 0, UIntPtr.Zero);
            for (int i = vkSequence.Length - 1; i >= 0; i--) keybd_event(vkSequence[i], 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
    }
}
