using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Timer = System.Windows.Forms.Timer;   // 和 System.Threading.Timer 区分
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3tr
{
    public partial class MainForm : Form
    {
        // ---------------- OBS 录制控制（Alt+F9） ----------------
        // 短按：开始 → 暂停 → 继续（按录制状态自动判断）
        // 双击：停止录制
        // 长按 800ms：打开录制保存目录
        //
        // 为什么要自己检测长按：RegisterHotKey 只给"按下"事件，没有松开事件。
        // 所以按下后用 40ms 轮询 GetAsyncKeyState 看键还按着没，松开时算时长。

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        private const int VK_MENU = 0x12, VK_LMENU = 0xA4, VK_RMENU = 0xA5;

        private Timer _obsTimer;              // System.Windows.Forms.Timer（注意 using 里有 Forms）
        private DateTime _obsDownUtc;
        private bool _obsLongFired;
        private uint _obsVk;
        private uint _obsMods;
        private Timer _obsRetryTimer;          // 注册失败后的补挂定时器（15 秒一次）
        private bool _obsRetryWarned;

        private string ObsHotkey
        {
            get { return string.IsNullOrEmpty(_settings.ObsHotkey) ? "Alt+F9" : _settings.ObsHotkey; }
        }

        /// <summary>挂 OBS 热键（启动时、改完设置后调用）。</summary>
        private void RegisterObsHotkey()
        {
            if (_hotkeys == null) return;
            if (!_settings.ObsEnabled)
            {
                Log.Write("OBS 热键未启用");
                return;
            }

            var spec = HotkeyUtil.Parse(ObsHotkey);
            if (!spec.Ok)
            {
                Log.Write("OBS 热键写法不对 [" + ObsHotkey + "]: " + spec.Error);
                return;
            }
            _obsVk = spec.Vk;
            _obsMods = spec.Modifiers;

            string err;
            if (_hotkeys.Register(ObsHotkey, () => OnObsKeyDown(), out err))
            {
                Log.Write("OBS 热键已挂载: " + ObsHotkey + "（短按 开始/停止并保存，长按 打开录制目录）");
            }
            else
            {
                // 带上实打实的诊断：组合本身 / 同 VK 换个修饰键 两种探针，
                // 用来区分"Alt+F9 被占了"和"这个进程根本挂不上热键"（之前只有一句笼统的提示）。
                string probeSelf = HotkeyManager.Probe(ObsHotkey);
                string probeOther = HotkeyManager.Probe("Ctrl+Alt+F9");
                Log.Write("OBS 热键注册失败 [" + ObsHotkey + "]: " + err +
                          "（探针 同组合=" + probeSelf + "，Ctrl+Alt+F9=" + probeOther + "）" +
                          "  已挂上: " + _hotkeys.Dump());
                if (err.IndexOf("占用", StringComparison.Ordinal) >= 0)
                {
                    // 先试自动换一个键：Alt+F9 是 NVIDIA 录屏（保存 / 即时重放）的默认键，
                    // 它一占住本程序就永远挂不上（实测：外部进程能挂、本进程 1409）。
                    if (TryObsFallbackHotkey()) return;
                    // 换的键也不行：保持自动补挂，元凶一让位就接上，不用重启本程序。
                    if (!_obsRetryWarned)
                    {
                        _obsRetryWarned = true;
                        Report("OBS 热键 " + ObsHotkey + " 被别的程序占用（主要嫌疑：NVIDIA 录屏的 Alt+F9）。" +
                               "已改为每 15 秒自动补挂，关掉占用它的绑定后会自动接上，不用重启。", true);
                    }
                    StartObsHotkeyRetry();
                }
            }
        }

        /// <summary>
        /// 原热键被占用时，自动换一个空着的组合（优先 Ctrl+Alt+F9），写回配置并提示一次。
        /// 为什么需要：Alt+F9 正好是 NVIDIA 录屏（保存/即时重放）的默认键，
        /// 被它占住时本进程怎么注册都是 1409（外部进程反而能挂上，所以以前一直误判成 OBS 自己）。
        /// </summary>
        private bool TryObsFallbackHotkey()
        {
            string original = ObsHotkey;
            string[] cands = { "Ctrl+Alt+F9", "Ctrl+Shift+F9", "Alt+Shift+F9", "Ctrl+Alt+F10" };
            foreach (string c in cands)
            {
                if (string.Equals(c, original, StringComparison.OrdinalIgnoreCase)) continue;
                if (HotkeyManager.Probe(c) != "ok") continue;
                string err;
                if (!_hotkeys.Register(c, () => OnObsKeyDown(), out err)) continue;
                var sp = HotkeyUtil.Parse(c);
                _obsVk = sp.Vk;
                _obsMods = sp.Modifiers;
                _settings.ObsHotkey = c;
                try { Config.Save(_configPath, _items, _settings); } catch { }
                Log.Write("OBS 热键自动改用 " + c + "（原 " + original + " 被占用，探针确认 " + c + " 可用）");
                Report("OBS 热键 " + original + " 被占用（多半是 NVIDIA 录屏），已自动改用 " + c +
                       "：短按开始/停止，长按打开录制目录。想换别的去「设置 → OBS」。", true);
                return true;
            }
            return false;
        }

        private void StartObsHotkeyRetry()
        {
            if (_obsRetryTimer == null)
            {
                _obsRetryTimer = new Timer { Interval = 15000 };
                _obsRetryTimer.Tick += (s, e) => RetryObsHotkey();
            }
            if (!_obsRetryTimer.Enabled) _obsRetryTimer.Start();
        }

        private void RetryObsHotkey()
        {
            try
            {
                if (_hotkeys == null || !_settings.ObsEnabled) { _obsRetryTimer.Stop(); return; }
                var spec = HotkeyUtil.Parse(ObsHotkey);
                if (!spec.Ok) { _obsRetryTimer.Stop(); return; }
                string err;
                if (_hotkeys.Register(ObsHotkey, () => OnObsKeyDown(), out err))
                {
                    _obsRetryTimer.Stop();
                    _obsVk = spec.Vk;
                    _obsMods = spec.Modifiers;
                    Log.Write("OBS 热键补挂成功: " + ObsHotkey);
                    Report("OBS 热键 " + ObsHotkey + " 已自动补挂成功（之前被占用）", false);
                }
            }
            catch { }
        }

        private void OnObsKeyDown()
        {
            _obsDownUtc = DateTime.UtcNow;
            _obsLongFired = false;
            if (_obsTimer == null)
            {
                _obsTimer = new Timer { Interval = 40 };
                _obsTimer.Tick += (s, e) => ObsKeyTick();
            }
            _obsTimer.Start();
        }

        private void ObsKeyTick()
        {
            bool down = IsObsKeyPhysicallyDown();
            double held = (DateTime.UtcNow - _obsDownUtc).TotalMilliseconds;

            if (down)
            {
                if (!_obsLongFired && held >= 800)
                {
                    _obsLongFired = true;
                    Task.Run(() => ObsOpenRecordFolder());
                }
            }
            else
            {
                _obsTimer.Stop();
                if (!_obsLongFired) ObsShortPress();
            }


        }

        private bool IsObsKeyPhysicallyDown()
        {
            if (_obsVk == 0) return false;
            if ((GetAsyncKeyState((int)_obsVk) & 0x8000) == 0) return false;
            // 修饰键也要还按着，否则算松开（防止"按住 F9 松开 Alt"被判成长按）
            if ((_obsMods & HotkeyUtil.MOD_ALT) != 0 &&
                (GetAsyncKeyState(VK_MENU) & 0x8000) == 0 &&
                (GetAsyncKeyState(VK_LMENU) & 0x8000) == 0 &&
                (GetAsyncKeyState(VK_RMENU) & 0x8000) == 0) return false;
            if ((_obsMods & HotkeyUtil.MOD_CONTROL) != 0 && (GetAsyncKeyState(0x11) & 0x8000) == 0) return false;
            if ((_obsMods & HotkeyUtil.MOD_SHIFT) != 0 && (GetAsyncKeyState(0x10) & 0x8000) == 0) return false;
            return true;
        }

        /// <summary>短按：没在录 → 开始；正在录（或暂停中）→ 停止并保存。</summary>
        private void ObsShortPress()
        {
            // 第二下就是"停止并保存"，不需要再等第二下来区分双击了 —— 立刻执行
            Task.Run(() => ObsToggleRecord());
        }

        // ---------------- 具体动作 ----------------
        /// <summary>短按的逻辑：没录就开，录着就停（停止时会照常保存文件）。</summary>
        private void ObsToggleRecord()
        {
            var st = ObsClient.GetRecordStatus();
            if (st == null)
            {
                Ui(() => Report("连不上 OBS：" + (string.IsNullOrEmpty(ObsClient.LastError) ? "WebSocket 没开？" : ObsClient.LastError), true));
                return;
            }
            Log.Write("OBS 热键: 当前 " + (st.Active ? (st.Paused ? "已暂停" : "录制中") : "未录制") + " → " + (st.Active ? "停止并保存" : "开始"));
            if (!st.Active)
            {
                bool ok = ObsClient.StartRecord();
                Ui(() => Report(ok ? "OBS 开始录制" : ("OBS 开始录制失败：" + ObsClient.LastError), !ok, 2000));
            }
            else
            {
                bool ok = ObsClient.StopRecord();
                Ui(() => Report(ok ? "OBS 已停止录制（文件已保存）" : ("OBS 停止失败：" + ObsClient.LastError), !ok, 2400));
            }
        }

        private void ObsStopRecord()
        {
            Log.Write("OBS 热键: 停止录制");
            bool ok = ObsClient.StopRecord();
            Ui(() => Report(ok ? "OBS 已停止录制" : ("OBS 停止失败：" + ObsClient.LastError), !ok, 2400));
        }

        private void ObsOpenRecordFolder()
        {
            string dir = ObsClient.GetRecordDirectory();
            Log.Write("OBS 热键: 打开录制目录（OBS 返回：" + (string.IsNullOrEmpty(dir) ? "空" : dir) + "）");
            if (string.IsNullOrEmpty(dir)) dir = _settings.ObsFolder;
            if (string.IsNullOrEmpty(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
                Ui(() => Report("已打开录制目录：" + dir, false, 2400));
            }
            catch (Exception ex)
            {
                Ui(() => Report("打开录制目录失败：" + ex.Message, true));
            }
        }

        // ---------------- OBS 开机自启 ----------------
        private const string ObsRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ObsRunValueName = "OBS Studio";

        /// <summary>
        /// 把 OBS 写进/移出开机自启。
        ///
        /// **不能用 HKCU\Run**：Run 项没法指定"工作目录"，登录时 Windows 会把 CWD 设成 System32，
        /// OBS 于是找不到 data\obs-studio\locale → 弹「Failed to find locale/en-US.ini」「Failed to load locale」
        /// （2026-11-05 用户实测的两个报错就是这个）。
        /// 正确做法：在「启动」文件夹放一个带"起始位置"的快捷方式。
        /// </summary>
        private bool ApplyObsAutoStart(bool enable, bool report)
        {
            try
            {
                // 先清掉老版本写进去的那条坏 Run 项
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ObsRunKeyPath, true))
                        if (k != null) k.DeleteValue(ObsRunValueName, false);
                }
                catch { }

                string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                string lnk = System.IO.Path.Combine(startup, "OBS Studio.lnk");

                if (enable)
                {
                    string exe = ObsClient.FindObsExe();
                    if (string.IsNullOrEmpty(exe)) { if (report) Report("没找到 obs64.exe，无法设置开机自启", true); return false; }
                    MakeShortcut(lnk, exe, System.IO.Path.GetDirectoryName(exe), "--minimize-to-tray");
                    Log.Write("OBS 开机自启已开启（启动文件夹快捷方式，带工作目录）: " + exe);
                }
                else
                {
                    try { if (System.IO.File.Exists(lnk)) System.IO.File.Delete(lnk); } catch { }
                    Log.Write("OBS 开机自启已关闭");
                }
                _settings.ObsAutoStart = enable;
                try { Config.Save(_configPath, _items, _settings); } catch { }
                if (report) Report(enable ? "OBS 已设为开机自启（最小化到托盘启动）" : "已取消 OBS 开机自启", false);
                return true;
            }
            catch (Exception ex)
            {
                if (report) Report("设置 OBS 自启失败：" + ex.Message, true);
                return false;
            }
        }

        /// <summary>用 WScript.Shell 建一个带 WorkingDirectory 的 .lnk（Run 项做不到这一点）。</summary>
        private static void MakeShortcut(string lnkPath, string target, string workDir, string args)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) throw new InvalidOperationException("WScript.Shell 不可用");
            object sh = Activator.CreateInstance(t);
            try
            {
                dynamic d = sh;
                dynamic sc = d.CreateShortcut(lnkPath);
                sc.TargetPath = target;
                if (!string.IsNullOrEmpty(workDir)) sc.WorkingDirectory = workDir;
                if (!string.IsNullOrEmpty(args)) sc.Arguments = args;
                sc.Save();
            }
            finally
            {
                try { System.Runtime.InteropServices.Marshal.ReleaseComObject(sh); } catch { }
            }
        }

        /// <summary>把 OBS 写进/移出 HKCU 的 Run 键（老实现，保留常量给清理用）。</summary>
        private bool ApplyObsAutoStartLegacy(bool enable, bool report)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ObsRunKeyPath, true))
                {
                    if (k == null) { if (report) Report("打不开注册表 Run 键", true); return false; }
                    if (enable)
                    {
                        string exe = ObsClient.FindObsExe();
                        if (string.IsNullOrEmpty(exe)) { if (report) Report("没找到 obs64.exe，无法设置开机自启", true); return false; }
                        k.SetValue(ObsRunValueName, "\"" + exe + "\" --minimize-to-tray");
                        Log.Write("OBS 开机自启已开启: " + exe);
                    }
                    else
                    {
                        k.DeleteValue(ObsRunValueName, false);
                        Log.Write("OBS 开机自启已关闭");
                    }
                }
                _settings.ObsAutoStart = enable;
                try { Config.Save(_configPath, _items, _settings); } catch { }
                if (report) Report(enable ? "OBS 已设为开机自启（最小化到托盘启动）" : "已取消 OBS 开机自启", false);
                return true;
            }
            catch (Exception ex)
            {
                if (report) Report("设置 OBS 自启失败：" + ex.Message, true);
                return false;
            }
        }

        /// <summary>
        /// 让 OBS 点 X 时只是收进系统托盘、不退出。
        /// 改的是 OBS 的 global.ini：[BasicWindow] SysTrayEnabled/SysTrayWhenClosed。
        /// OBS 退出时会重写这个文件，但它自己就认识这几个键，所以改一次能长期保持；
        /// 万一被改回去，程序启动时会再纠正一次。
        /// </summary>
        private void EnsureObsTrayOnClose(bool report)
        {
            try
            {
                string ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                          "obs-studio", "global.ini");
                if (!File.Exists(ini)) { if (report) Report("没找到 OBS 的 global.ini（OBS 启动过一次才会有）", true); return; }

                var lines = new List<string>(File.ReadAllLines(ini));
                int sec = lines.FindIndex(l => l.Trim().Equals("[BasicWindow]", StringComparison.OrdinalIgnoreCase));
                if (sec < 0)
                {
                    lines.Add("[BasicWindow]");
                    lines.Add("SysTrayEnabled=true");
                    lines.Add("SysTrayMinimizeToTray=true");
                }
                else
                {
                    SetIniKey(lines, sec, "SysTrayEnabled", "true");
                    SetIniKey(lines, sec, "SysTrayMinimizeToTray", "true");
                }
                File.WriteAllLines(ini, lines, new System.Text.UTF8Encoding(false));
                // 注意：OBS 32 已经从二进制里删掉了 SysTrayWhenClosed，
                // 也就是说"点 X 收进托盘"这个功能没有了，点 X 一定退出。
                // 能用的只有「最小化到系统托盘」+ 本程序的常驻后台兜底。
                Log.Write("OBS 托盘设置已写入（最小化到托盘；注意 OBS 32 点 X 仍会退出）");
                if (report) Report("已开启 OBS「最小化到系统托盘」。注意 OBS 32 已移除「点 X 收进托盘」，" +
                                   "请用最小化按钮；或打开本程序的「OBS 常驻后台」自动拉回", false);
            }
            catch (Exception ex) { Log.Write("设置 OBS 托盘行为失败: " + ex.Message); }
        }

        /// <summary>在 ini 的某个段落里设置键值（没有就追加到该段末尾）。</summary>
        private static void SetIniKey(List<string> lines, int secIdx, string key, string value)
        {
            for (int i = secIdx + 1; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("[")) break;                       // 到下一段了
                if (t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) { lines[i] = key + "=" + value; return; }
            }
            lines.Insert(secIdx + 1, key + "=" + value);
        }

        /// <summary>
        /// 把「OBS 开机自启」留下的痕迹清掉：启动文件夹快捷方式 + 老版本写进 HKCU\Run 的值。
        /// 只删东西、不改配置、不弹提示，可反复调用；供「自启已关闭」时做一次兜底清理。
        /// </summary>
        private static void RemoveObsStartupArtifacts()
        {
            try
            {
                string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                string lnk = System.IO.Path.Combine(startup, "OBS Studio.lnk");
                if (System.IO.File.Exists(lnk)) { System.IO.File.Delete(lnk); Log.Write("已删除启动文件夹里的 OBS Studio.lnk"); }
            }
            catch { }
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ObsRunKeyPath, true))
                    if (k != null) k.DeleteValue(ObsRunValueName, false);
            }
            catch { }
        }

        /// <summary>
        /// 启动时：只有用户明确开了「OBS 开机自启」(@obsAutoStart=1) 才把 OBS 拉起来；
        /// 关着就完全不动 OBS（2026-11-24 用户要求取消强制自启：以前这里是无条件 LaunchObs）。
        /// </summary>
        private void EnsureObsStarted()
        {
            try
            {
                EnsureObsTrayOnClose(false);             // 点 X 只收进托盘（OBS 自己不可靠，下面还有看门狗）
                StartObsWatchdog();                      // 被关掉就自动拉起来（受 @obsKeepAlive 控制，默认关）
                if (!_settings.ObsAutoStart)
                {
                    RemoveObsStartupArtifacts();
                    Log.Write("OBS 开机自启: 已关闭（不自动拉起 OBS，按 OBS 热键时仍可手动用）");
                    return;
                }
                ApplyObsAutoStart(true, false);          // 会按当前实际路径校正启动文件夹快捷方式
                if (!ObsClient.IsObsRunning())
                {
                    string err = ObsClient.LaunchObs();
                    if (err != null) Log.Write("自动启动 OBS 失败: " + err);
                    else Log.Write("已自动启动 OBS（最小化到托盘）");
                }
            }
            catch (Exception ex) { Log.Write("EnsureObsStarted 失败: " + ex.Message); }
        }

        // ---------------- OBS 常驻后台（看门狗） ----------------
        // 为什么需要：OBS 自己的「点 X 收进托盘」在某些机器上不可靠
        //（托盘图标被折叠进溢出区后，它判定为没有托盘图标就直接退出了），
        // 实测日志里有正常的 "Shutting down"。所以这里由本程序兜底：
        // 每 10 秒看一眼，OBS 没了就按原来的方式（最小化到托盘）拉起来。
        private Timer _obsWatch;

        private void StartObsWatchdog()
        {
            if (_obsWatch != null) return;
            _obsWatch = new Timer { Interval = 10000 };
            _obsWatch.Tick += (s, e) =>
            {
                try
                {
                    if (_inGameMode) return;                       // 打游戏时别在后台拉起 OBS / 弹提示
                    if (!_settings.ObsEnabled || !_settings.ObsKeepAlive) return;
                    if (ObsClient.IsObsRunning()) return;
                    string err = ObsClient.LaunchObs();
                    if (err != null) { Log.Write("自动拉起 OBS 失败: " + err); return; }
                    Log.Write("OBS 被关掉了，已自动重新启动（常驻后台）");
                    Report("OBS 被关掉了，已自动重新启动（托盘右键可关掉「OBS 常驻后台」）", false, 3000);
                    // 上次如果是被强杀的，OBS 会弹崩溃询问框：等它出来，点「以正常模式运行」
                    Task.Run(() => { Thread.Sleep(7000); TryDismissObsCrashDialog(); });
                }
                catch (Exception ex) { Log.Write("OBS 看门狗异常: " + ex.Message); }
            };
            _obsWatch.Start();
        }

        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT_OBS r);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT_OBS { public int Left, Top, Right, Bottom; }

        /// <summary>
        /// OBS 非正常退出后再启动会弹「检测到 OBS Studio 崩溃」询问框，
        /// 两个按钮：以安全模式运行（会禁用 WebSocket！）/ 以正常模式运行。
        /// OBS 32 已经删掉了 --disable-shutdown-check 参数，所以这里自己处理：
        /// 认出这个框就点右边那个「以正常模式运行」，保证 WebSocket 还能用。
        /// </summary>
        private void TryDismissObsCrashDialog()
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    IntPtr h = IntPtr.Zero;
                    foreach (var p in Process.GetProcessesByName("obs64"))
                    {
                        IntPtr ph = p.MainWindowHandle;
                        if (ph == IntPtr.Zero) continue;
                        if ((p.MainWindowTitle ?? "").IndexOf("崩溃", StringComparison.Ordinal) < 0) continue;
                        h = ph;
                        break;
                    }
                    if (h == IntPtr.Zero) return;                      // 没有这个框，收工

                    // 先挪到固定位置 + 置前，坐标才稳（实测直接按 GetWindowRect 算偶尔点不中）
                    SetWindowPos(h, IntPtr.Zero, 200, 200, 0, 0, 0x0001 | 0x0004 | 0x0010);  // NOSIZE|NOZORDER|NOACTIVATE
                    SetForegroundWindow(h);
                    Thread.Sleep(300);

                    RECT_OBS r;
                    if (!GetWindowRect(h, out r)) continue;
                    int w = r.Right - r.Left, ht = r.Bottom - r.Top;
                    if (w < 250 || w > 900 || ht < 90 || ht > 300) continue;

                    // 底部两个按钮：左「以安全模式运行」、右「以正常模式运行」——点右边那个
                    int x = r.Left + (int)(w * 0.845);
                    int y = r.Top + (int)(ht * 0.815);
                    SetCursorPos(x, y);
                    Thread.Sleep(200);
                    mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(120);
                    mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                    Log.Write("OBS 弹了崩溃询问框，已点「以正常模式运行」（第 " + attempt + " 次；安全模式会禁用 WebSocket）");

                    Thread.Sleep(2500);
                    // 校验：框还在就再试
                    bool still = false;
                    foreach (var p in Process.GetProcessesByName("obs64"))
                    {
                        if (p.MainWindowHandle != IntPtr.Zero &&
                            (p.MainWindowTitle ?? "").IndexOf("崩溃", StringComparison.Ordinal) >= 0) { still = true; break; }
                    }
                    if (!still) return;
                }
                catch (Exception ex) { Log.Write("处理 OBS 崩溃框失败: " + ex.Message); return; }
            }
            Log.Write("OBS 崩溃框点了 3 次还在，请手动选「以正常模式运行」");
        }

        /// <summary>OBS 自己改了录制状态时也弹一下（比如你在 OBS 里手动点了开始）。</summary>
        private void HookObsEvents()
        {
            try
            {
                ObsClient.StateChanged += (desc, active) => Ui(() => Report(desc, false, 1800));
            }
            catch { }
        }
    }
}
