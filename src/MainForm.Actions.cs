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
        // FxSound 动作的闸门与版本号：保证同一时刻只有一个动作在跑，且后发的取代先发的
        private static readonly object _fxGate = new object();
        private static int _fxGen;
        // 上次成功下发给 FxSound 的状态。用它做幂等判断：
        // 每次调 FxSound 命令行都会让音频端点重建一次（听感上"颤一下"），状态没变就一条都别发。
        private static string _fxLastOutput = null;
        private static string _fxLastPreset = null;
        private static DateTime _fxLastUtc = DateTime.MinValue;

        /// <summary>调音引擎是不是"内置"（走 Equalizer APO，完全不碰 FxSound）。</summary>
        private bool IsBuiltinTune()
        {
            return string.Equals(_settings.TuneEngine, "builtin", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 切完 3 秒再回看一眼：用户反复遇到"切到花再，过一会儿又跑回 XIBERIA"，
        /// 而日志里一点痕迹都没有。这里用子进程读真实状态，变了就把时间点和前后设备写清楚，
        /// 至少下次能指认是谁（Windows / 驱动 / Nahimic 之类）动的手。
        /// </summary>
        private void VerifySwitchSoon(string target)
        {
            if (_inGameMode) return;      // 游戏里不额外起子进程（那一下也会卡）
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(3000);
                    string now = AudioEndpoints.GetDefaultNameExternal(EDataFlow.eRender);
                    if (!string.IsNullOrEmpty(now) &&
                        !string.Equals(now, target, StringComparison.OrdinalIgnoreCase))
                        Log.Write("⚠ 切到「" + target + "」3 秒后，默认输出变成「" + now + "」（不是本程序切的）");
                }
                catch { }
            });
        }

        private void DoAudio(HotkeyItem it)
        {
            var ep = AudioEndpoints.FindByName(EDataFlow.eRender, it.Device);
            if (ep == null) { Report("找不到输出设备：" + it.Device, true); return; }

            // 内置调音模式：EQ 由 Equalizer APO 按设备名自动套用，我们只负责把系统默认设备
            // 切到那台物理设备。全程不碰 FxSound —— 不动电源、不 spawn、零断音。
            if (IsBuiltinTune())
            {
                // 内置模式下 FxSound 必须让位：它只要开着电源，就会把系统默认设备抢回自己的虚拟设备，
                // 那样 Equalizer APO 挂在物理设备上的 EQ 就永远用不到。所以这里直接退出它（一次即可）。
                try
                {
                    if (FxSound.IsRunning())
                    {
                        Log.Write("内置调音模式：先退出 FxSound，否则它会一直抢默认设备");
                        FxSound.ExitProcess();
                        System.Threading.Thread.Sleep(800);
                    }
                }
                catch { }

                bool okb = AudioEndpoints.SetByNameFast(EDataFlow.eRender, it.Device, true);
                // 即使这一次没抢到（被 XIBERIA Audio Center 之类抢回），也记住"用户要的是这台"，
                // 交给 2 秒一次的输出锁定去守 —— 用户要的是结果，不是一行"失败"。
                _lastPhysicalOutput = it.Device;
                if (okb)
                {
                    if (!string.Equals(_settings.LastPhysicalOutput, it.Device, StringComparison.OrdinalIgnoreCase))
                    {
                        _settings.LastPhysicalOutput = it.Device;
                        try { Config.Save(_configPath, _items, _settings); } catch { }
                    }
                    VerifySwitchSoon(it.Device);
                }
                string msgb = okb ? ("输出 → " + ep.Name) : ("设置默认输出失败：" + ep.Name);
                // 内置模式下顺手告诉用户套的是哪个 EQ 预设（之前没显示，看不出来到底用了哪个方案）
                if (!string.IsNullOrEmpty(it.FxPreset))
                    msgb += "   |   EQ 预设: " + it.FxPreset;
                if (!string.IsNullOrEmpty(it.Mic))
                {
                    var mic = AudioEndpoints.FindByName(EDataFlow.eCapture, it.Mic);
                    if (mic == null)
                    {
                        msgb += "   |   找不到麦克风：" + it.Mic;
                        Log.Write("关联麦克风失败: 找不到「" + it.Mic + "」");
                    }
                    else
                    {
                        // 麦克风同样走"快路"：本进程一次 → 不行交子进程，避免读回失效时误报"设置失败"
                        bool okMic = AudioEndpoints.SetByNameFast(EDataFlow.eCapture, mic.Name, _settings.MicAllRoles);
                        if (!okMic)
                            Log.Write("关联麦克风失败: " + mic.Name +
                                      (AudioEndpoints.LastError.Length > 0 ? "（" + AudioEndpoints.LastError + "）" : ""));
                        string micNow = AudioEndpoints.GetDefaultName(EDataFlow.eCapture);
                        msgb += okMic ? ("   |   麦克风 → " + mic.Name)
                                      : ("   |   麦克风设置失败（现在 " + (string.IsNullOrEmpty(micNow) ? "读不到" : micNow) + "）");
                    }
                }
                if (okb) msgb += GuardTargetVolume(it.Device);

                // 手动切设备，清掉游戏覆盖（游戏的特殊调音不该跟着跑到别的设备/链路上）
                if (!string.IsNullOrEmpty(_tuneGameDevice))
                {
                    Log.Write("手动切设备 → 清除游戏覆盖 [" + _tuneGameDevice + " → " + _tuneGamePreset + "]");
                    ClearGameTune();
                    try { List<string> m2; WriteTuneConfig(out m2); } catch { }
                }

                // 切设备后把 FxSound DSP 的参数换成这台设备的预设
                if (okb && _settings.FxDsp && !string.IsNullOrEmpty(it.FxPreset))
                {
                    var tp = _tunePresets.Find(x => string.Equals(x.Name, it.FxPreset, StringComparison.OrdinalIgnoreCase));
                    if (tp == null) tp = _tunePresets.Find(x => x.Name.IndexOf(it.FxPreset, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (tp != null) RefreshFxDspParams(tp, "切设备 " + ep.Name);
                    else msgb += "   |   ⚠ 找不到调音预设「" + it.FxPreset + "」";
                }

                Report(msgb, !okb);
                return;
            }

            // 先把“这次会不会让 FxSound 处于开”算清楚：
            // FxSound 开着的时候系统默认设备是它自己（FxSound Audio Enhancer），
            // 我们这时候再去设系统默认设备，就会跟它抢 —— 表现出来就是设置里两个设备来回跳。
            string want = it.FxPower;
            if (want == "" && !string.IsNullOrEmpty(it.FxPreset)) want = "on";   // 填了预设就默认要开
            bool fxKnownOn = _fxStatus != null && _fxStatus.Running && (_fxStatus.Power ?? false);
            bool fxWillBeOn = want == "on" || (want == "" && fxKnownOn);

            bool ok = true;
            string msg;
            // 要"关 FxSound"的项：此刻 FxSound 还占着默认设备，现在去切一定失败
            // （现象就是"设置默认输出失败"，而且声音变正常了、输出却还留在原来那台）。
            // 所以这一步推迟到 ApplyFxSound 里、FxSound 真正让位之后再切。
            bool deferDefault = (want == "off");

            if (fxWillBeOn)
            {
                // 交给 FxSound 内部路由，别碰系统默认设备（碰了就打架）
                msg = "输出交给 FxSound → " + ep.Name;
            }
            else if (deferDefault)
            {
                msg = "输出 → " + ep.Name;      // 真正切换在关掉 FxSound 之后
            }
            else
            {
                ok = AudioEndpoints.SetDefault(ep.Id, true);
                msg = ok ? ("输出 → " + ep.Name) : ("设置默认输出失败：" + ep.Name);
                if (ok) msg += GuardTargetVolume(it.Device);
            }

            if (!string.IsNullOrEmpty(it.Mic))
            {
                var mic = AudioEndpoints.FindByName(EDataFlow.eCapture, it.Mic);
                if (mic == null)
                {
                    msg += "   |   找不到麦克风：" + it.Mic;
                    Log.Write("关联麦克风失败: 找不到「" + it.Mic + "」");
                }
                else
                {
                    bool api2 = AudioEndpoints.SetByNameFast(EDataFlow.eCapture, mic.Name, _settings.MicAllRoles);
                    string micNow = AudioEndpoints.GetDefaultName(EDataFlow.eCapture);
                    Log.Write("关联麦克风 [" + mic.Name + "] → " + (api2 ? "已生效" : "未生效") +
                              "（当前默认麦克风=" + (string.IsNullOrEmpty(micNow) ? "读不到" : micNow) +
                              "，allRoles=" + _settings.MicAllRoles +
                              (AudioEndpoints.LastError.Length > 0 ? "，LastError=" + AudioEndpoints.LastError : "") + "）");
                    msg += api2 ? ("   |   麦克风 → " + mic.Name)
                                : ("   |   麦克风设置失败（现在 " + (string.IsNullOrEmpty(micNow) ? "读不到" : micNow) + "）");
                }
            }

            if (fxWillBeOn || want == "off" || fxKnownOn)
            {
                // 先占住这一张卡片，等 FxSound 那边有结果了就地改文字（全程右下角只有一个弹窗）
                Report(msg + "   |   FxSound 处理中…", !ok, 8000);
                ApplyFxSound(it, msg);
                return;
            }
            Report(msg, !ok);
        }

        private void ApplyFxSound(HotkeyItem it, string baseMsg = null)
        {
            string want = it.FxPower;
            string preset = it.FxPreset;
            string device = it.Device;
            string exe = _settings.FxExe;

            int myGen = ++_fxGen;          // 在 UI 线程取号：号越小越早，保证"后发取代先发"
            Task.Run(() =>
            {
                var notes = new List<string>();
                var errors = new List<string>();
                // 串行化 + 版本号：同一时刻只允许一个 FxSound 动作在跑，且后发的取代先发的。
                // 实测踩过——游戏配置的「套用」和「回退」是两个并发后台任务，命令交错执行，
                // 最后落在"输出=X / 预设=Y"这种半套用状态（日志里 CS2 和 Default 互相覆盖）。
                System.Threading.Monitor.Enter(_fxGate);
                try
                {
                    if (myGen != _fxGen)
                    {
                        Log.Write("FxSound 动作被更新的请求取代，跳过 [" + it.Label + "]");
                        return;                      // finally 会释放闸门
                    }
                    // 超过一分钟没用过我们自己的记录，就重新以配置文件为准
                    // （用户可能直接在 FxSound 界面里改过预设/输出）
                    if ((DateTime.UtcNow - _fxLastUtc) > TimeSpan.FromSeconds(60))
                    {
                        try
                        {
                            var st0 = FxSound.GetStatus(exe, false);   // 只读文件，不 spawn
                            if (!string.IsNullOrEmpty(st0.OutputDevice)) _fxLastOutput = st0.OutputDevice;
                            if (!string.IsNullOrEmpty(st0.CurrentPreset)) _fxLastPreset = st0.CurrentPreset;
                        }
                        catch { }
                    }
                    // 刚切完系统默认设备，音频服务还在切换中；FxSound 这会儿去接管设备容易卡，先给它一点缓冲
                    System.Threading.Thread.Sleep(600);

                    // 显式的开/关都是幂等的，不需要先读状态（读文件还可能读到 3 秒前的旧值）
                    if (want == "" && !string.IsNullOrEmpty(preset)) want = "on";

                    bool on;
                    bool turnedOn = false;
                    bool skipTail = false;      // 旁路分支自己把输出+预设都做完了，别再重复调用
                    if (want == "on")
                    {
                        // 已经开着就别动：先读配置文件（不 spawn），避免为了确认状态多重建一次端点
                        bool? fileOn = FxSound.ReadPowerFromSettings();
                        if (fileOn.HasValue && fileOn.Value)
                        {
                            on = true;
                            notes.Add("FxSound 本来就是开的");
                        }
                        else
                        {
                            string e = FxSound.SetPower(exe, true);
                            if (e != null) { errors.Add(e); on = false; }
                            else
                            {
                                on = true;
                                turnedOn = FxSound.LastPowerChanged;
                                notes.Add(turnedOn ? "FxSound 开" : "FxSound 本来就是开的");
                                // 真开了电源时，它会把自己记忆的旧输出设备再套一遍，等它套完再设，免得被覆盖
                                if (turnedOn) System.Threading.Thread.Sleep(1700);
                            }
                        }
                    }
                    else if (want == "off")
                    {
                        // 【语义变更】不再关 FxSound 的电源。
                        // 关电源会让 Windows 重建音频端点、重新分配默认设备，每一次都是一次断音
                        // ——用户听到的"响一秒停一秒"就是电源反复开关造成的。
                        // 改成"旁路"：FxSound 一直开着，只把预设切成旁路预设
                        //（Default = 六个效果量全 0 + 10 段 EQ 全 0，等于真正的关增益）。
                        string bp = string.IsNullOrEmpty(_settings.FxBypassPreset) ? "Default" : _settings.FxBypassPreset;
                        if (string.Equals(_fxLastPreset, bp, StringComparison.OrdinalIgnoreCase))
                            notes.Add("增益本来就是关的（" + bp + "），跳过");
                        else
                        {
                            string eb = FxSound.SetPreset(exe, bp);
                            if (eb != null) errors.Add("关增益失败：" + eb);
                            else { notes.Add("增益已关（" + bp + "）"); _fxLastPreset = bp; }
                        }

                        if (!string.IsNullOrEmpty(device))
                        {
                            if (string.Equals(_fxLastOutput, device, StringComparison.OrdinalIgnoreCase))
                                notes.Add("输出本来就是 " + device + "，跳过");
                            else
                            {
                                string eo = FxSound.SetOutputDevice(exe, device);
                                if (eo != null) errors.Add(eo);
                                else { notes.Add("输出 → " + device); _fxLastOutput = device; }
                            }
                        }
                        on = true;
                        skipTail = true;
                    }
                    else
                    {
                        // 不主动改电源：读配置文件判断（不 spawn）
                        bool? fileOn = FxSound.ReadPowerFromSettings();
                        on = fileOn ?? false;
                        if (!on) notes.Add("FxSound 未开，只切系统默认设备");
                    }

                    if (!skipTail && on && !string.IsNullOrEmpty(device))
                    {
                        if (string.Equals(_fxLastOutput, device, StringComparison.OrdinalIgnoreCase))
                        {
                            notes.Add("输出本来就是 " + device + "，跳过（不重建音频流）");
                            goto afterOutput;
                        }
                        string e = FxSound.SetOutputDevice(exe, device);
                        if (e != null) { if (want != "") errors.Add(e); }
                        else
                        {
                            notes.Add("FxSound 输出 → " + device);
                            // 刚开过电源的话，核对一次实际输出设备，被它套回旧的就在这里补正
                            if (turnedOn)
                            {
                                System.Threading.Thread.Sleep(500);
                                var chk = FxSound.GetStatus(exe, true);
                                if (!string.IsNullOrEmpty(chk.OutputDevice) &&
                                    !string.Equals(chk.OutputDevice, device, StringComparison.OrdinalIgnoreCase))
                                {
                                    Log.Write("FxSound 输出被改回 " + chk.OutputDevice + "，补发一次");
                                    if (FxSound.SetOutputDevice(exe, device) == null)
                                        notes[notes.Count - 1] = "FxSound 输出 → " + device + "（已补正）";
                                }
                            }
                        }
                    }
                    afterOutput:
                    if (!skipTail && on && !string.IsNullOrEmpty(preset))
                    {
                        if (string.Equals(_fxLastPreset, preset, StringComparison.OrdinalIgnoreCase))
                            notes.Add("预设本来就是 " + preset + "，跳过（不重建音频流）");
                        else
                        {
                            System.Threading.Thread.Sleep(200);
                            string e = FxSound.SetPreset(exe, preset);
                            if (e != null) errors.Add(e);
                            else { notes.Add("预设 → " + preset); _fxLastPreset = preset; }
                        }
                    }

                    // FxSound 开着时，系统的「默认通信设备」容易被上一次切换留在别的设备上
                    // （表现为语音软件的声音跑到耳机去）。这里把三个角色统一到当前默认设备上。
                    // 旁路分支不碰默认设备（它本来就该一直停在 FxSound 虚拟设备上）。
                    if (!skipTail && on)
                    {
                        string defId = AudioEndpoints.GetDefaultId(EDataFlow.eRender);
                        if (!string.IsNullOrEmpty(defId) && AudioEndpoints.SetDefault(defId, true))
                            Log.Write("已尝试把三个角色统一到当前设备（" + AudioEndpoints.ShortId(defId) + "），实际: " +
                                      AudioEndpoints.DescribeDefaults(EDataFlow.eRender));
                    }
                    // 不再无条件 RefreshStatus：那也是一次 spawn（=一次端点重建）。
                    // 我们刚下发过什么自己就知道，不需要再问它。
                    _fxLastUtc = DateTime.UtcNow;

                    // 防呆：目标设备自己是静音/0% 的话，切过去也没声音，很容易被误判成切换失败
                    string guard = GuardTargetVolume(device);
                    if (!string.IsNullOrEmpty(guard)) notes.Add(guard.Trim('（', '）'));
                }
                catch (Exception ex) { errors.Add(ex.Message); }
                finally { System.Threading.Monitor.Exit(_fxGate); }

                Ui(() =>
                {
                    string tail = notes.Count > 0 ? string.Join(" / ", notes.ToArray()) : "";
                    Log.Write("FxSound 结果: " + (errors.Count > 0 ? ("错误: " + string.Join("; ", errors.ToArray())) : "") +
                              (tail == "" ? "" : ("  " + tail)));
                    string head = string.IsNullOrEmpty(baseMsg) ? "" : (baseMsg + "   |   ");
                    if (errors.Count > 0)
                        Report(head + "FxSound: " + string.Join("; ", errors.ToArray()) +
                               (tail == "" ? "" : "   (" + tail + ")"), true);
                    else if (tail != "")
                        Report(head + tail, false);      // 同一个卡片就地换文字，1 秒后消失
                    else if (!string.IsNullOrEmpty(baseMsg))
                        Report(baseMsg, false);
                    RefreshFx(false);
                });
            });
        }

        /// <summary>
        /// 防呆：切过去之后，检查「目标设备自己」是不是静音或音量 0。
        /// 实测踩过这个坑：花再这台设备本身被静音成 0%（用户自己静的），切过去后没声音，
        /// 很容易被当成"切换失败"去查错方向。
        /// 处理：静音就解除；音量是 0% 就抬到 SilentFloor（默认 30%）；并写进卡片和日志。
        /// 关掉这个行为：配置里 @unmuteOnSwitch=0。
        /// </summary>
        private string GuardTargetVolume(string deviceName)
        {
            if (!_settings.UnmuteOnSwitch || string.IsNullOrEmpty(deviceName)) return "";
            try
            {
                var ep = AudioEndpoints.FindByName(EDataFlow.eRender, deviceName);
                if (ep == null) return "";
                int pct; bool muted;
                if (!AudioEndpoints.GetEndpointVolume(ep.Id, out pct, out muted)) return "";
                if (!muted && pct > 0) return "";

                int floor = _settings.SilentFloor <= 0 ? 30 : _settings.SilentFloor;
                int target = pct <= 0 ? floor : pct;
                if (muted) AudioEndpoints.SetEndpointMuted(ep.Id, false);
                if (pct <= 0) AudioEndpoints.SetEndpointVolume(ep.Id, target);

                string why = muted && pct <= 0 ? "静音且音量 0%" : (muted ? "静音" : "音量 0%");
                Log.Write("防呆 [" + ep.Name + "] 原来是" + why + " → 已解除，音量=" + target + "%");
                return "（这台设备原来" + why + "，已自动解除并设为 " + target + "%）";
            }
            catch { return ""; }
        }

        /// <summary>
        /// 托盘「重启 FxSound」：结束 FxSound 再干净启动，并按记录的状态重新套用输出 + 预设。
        /// 用途：FxSound 卡住、声音发颤/断续时，不用手动去任务管理器结束进程。
        /// 代价：结束进程会让音频端点重建一次，声音会断 1~2 秒。
        /// </summary>
        private void RestartFxAndReapply()
        {
            Report("正在重启 FxSound…（声音会断一下）", false);
            string exe = _settings.FxExe;
            string wantOut, wantPre;
            lock (_fxGate) { wantOut = _fxLastOutput; wantPre = _fxLastPreset; }
            Task.Run(() =>
            {
                lock (_fxGate)
                {
                    _fxGen++;                      // 让还在排队的动作作废
                    try
                    {
                        FxSound.ExitProcess();
                        System.Threading.Thread.Sleep(800);
                        _fxLastOutput = null; _fxLastPreset = null; _fxLastUtc = DateTime.MinValue;

                        string e = FxSound.SetPower(exe, true);    // 干净启动并开电源
                        if (e != null) { Ui(() => Report("重启 FxSound 失败：" + e, true)); return; }
                        System.Threading.Thread.Sleep(1500);

                        var done = new List<string>();
                        if (!string.IsNullOrEmpty(wantOut) && FxSound.SetOutputDevice(exe, wantOut) == null)
                        { _fxLastOutput = wantOut; done.Add("输出 → " + wantOut); }
                        if (!string.IsNullOrEmpty(wantPre) && FxSound.SetPreset(exe, wantPre) == null)
                        { _fxLastPreset = wantPre; done.Add("预设 → " + wantPre); }

                        _fxLastUtc = DateTime.UtcNow;
                        string msg = "FxSound 已重启" + (done.Count > 0 ? "  |  " + string.Join(" / ", done.ToArray()) : "");
                        Log.Write("托盘菜单: " + msg);
                        Ui(() => Report(msg, false));
                    }
                    catch (Exception ex)
                    {
                        Log.Write("重启 FxSound 异常: " + ex.Message);
                        Ui(() => Report("重启 FxSound 出错：" + ex.Message, true));
                    }
                }
            });
        }

        /// <summary>
        /// 托盘「重启音频服务」：重启 Windows Audio（Audiosrv）。需要管理员权限，
        /// 非管理员时明确提示，而不是静默失败。用于音频栈卡死、设备列表异常。
        /// </summary>
        private void RestartAudioService()
        {
            Report("正在重启 Windows 音频服务…（声音会断约 1 秒）", false);
            Task.Run(() =>
            {
                string msg = "";
                bool ok = false;
                try
                {
                    var psi = new ProcessStartInfo("net.exe", "stop Audiosrv /y")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    using (var p = Process.Start(psi))
                    {
                        string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                        p.WaitForExit(15000);
                        ok = o.IndexOf("拒绝访问", StringComparison.Ordinal) < 0 &&
                             o.IndexOf("denied", StringComparison.OrdinalIgnoreCase) < 0 &&
                             o.IndexOf("发生系统错误 5", StringComparison.Ordinal) < 0;
                        msg = ok ? "" : "需要管理员权限";
                    }
                    if (ok)
                    {
                        System.Threading.Thread.Sleep(1200);
                        var psi2 = new ProcessStartInfo("net.exe", "start Audiosrv")
                        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                        using (var p2 = Process.Start(psi2)) { p2.WaitForExit(15000); }
                        msg = "音频服务已重启";
                    }
                }
                catch (Exception ex) { ok = false; msg = "重启失败：" + ex.Message; }

                Log.Write("托盘菜单: " + msg);
                string m = msg;
                bool o2 = ok;
                Ui(() => Report(o2 ? m : (m + "（请以管理员身份运行 AudioMon3tr）"), !o2));
            });
        }

        private void DoMic(HotkeyItem it)
        {
            var ep = AudioEndpoints.FindByName(EDataFlow.eCapture, it.Device);
            if (ep == null)
            {
                Log.Write("麦克风切换失败: 找不到「" + it.Device + "」");
                Report("找不到麦克风：" + it.Device, true);
                return;
            }
            // 走和输出设备同一套逻辑：多候选 + 唤醒 + 逐角色补设 + 子进程兜底
            bool api = AudioEndpoints.SetDefaultByNameRetry(EDataFlow.eCapture, it.Device, _settings.MicAllRoles, 3, 250);
            string now = AudioEndpoints.GetDefaultName(EDataFlow.eCapture);
            if (string.IsNullOrEmpty(now))
            {
                // 本进程读不到就换子进程读，别用"读不到"当成"失败"
                try { now = AudioEndpoints.GetDefaultNameExternal(EDataFlow.eCapture) ?? ""; } catch { }
            }
            // 以"读回来的当前默认麦克风"为准：API 有时对"通信"角色返回失败，但实际已经切过去了
            bool real = string.Equals(now, ep.Name, StringComparison.OrdinalIgnoreCase);
            Log.Write("麦克风切换 [" + ep.Name + "] → " + (real ? "已生效" : "未生效") +
                      "（API=" + (api ? "成功" : "失败") + "，LastError=" + (AudioEndpoints.LastError ?? "") +
                      "，当前默认麦克风=" + now + "，allRoles=" + _settings.MicAllRoles + "）");
            Report(real ? ("麦克风 → " + ep.Name) : ("设置默认麦克风失败：" + ep.Name + "（现在还是 " + now + "）"), !real);
        }

        private void DoWall(string cmd, string okMsg)
        {
            // 控制 Wallpaper Engine 要等子进程退出（最多 4 s），绝不能放 UI 线程干等
            string wePath = _settings.WePath;
            Task.Run(() =>
            {
                string err;
                bool ok = WallpaperEngine.Control(wePath, cmd, out err);
                Ui(() =>
                {
                    if (ok) Log.Write("墙纸: " + okMsg);
                    else Log.Write("墙纸: 失败 " + err);
                    Report(ok ? okMsg : err, !ok);
                });
            });
        }

        /// <summary>
        /// 墙纸「停止」= 定格当前画面 + 让 Wallpaper Engine 卸载壁纸（释放显存）。
        /// 为什么不直接 stop：stop 会让桌面退回 Windows 壁纸、画面跳变太大；
        /// 所以先把当前那一帧截下来设成静态壁纸，再 stop —— 显存释放了，画面还停在那一帧。
        /// </summary>
        private void DoWallStop()
        {
            if (!_settings.FreezeOnStop)
            {
                DoWall("stop", "墙纸：已停止（显存已释放）");
                return;
            }
            Report("墙纸：正在定格这一帧…", false);
            string wePath = _settings.WePath;
            Task.Run(() =>
            {
                string note;
                try
                {
                    DesktopFreeze.SaveWallpaperBefore();          // 记住原桌面壁纸，播放时还原
                    bool shot = DesktopFreeze.Capture(DesktopFreeze.FreezeFile);
                    bool set = shot && DesktopFreeze.SetWallpaper(DesktopFreeze.FreezeFile, true);   // true = 多屏跨屏样式
                    note = shot ? (set ? "画面已定格" : "截到图但设壁纸失败") : "定格失败（会退回桌面）";
                    Log.Write("墙纸定格: " + note + "  " + DesktopFreeze.FreezeFile);
                }
                catch (Exception ex)
                {
                    note = "定格异常: " + ex.Message;
                    Log.Write("墙纸定格异常: " + ex.Message);
                }

                string err;
                bool ok = WallpaperEngine.Control(wePath, "stop", out err);
                Ui(() =>
                {
                    if (!ok) Report(err, true);
                    else Report("墙纸：已停止（显存已释放）  |  " + note, false);
                });
            });
        }

        /// <summary>墙纸「播放」= 恢复播放，并把定格时换掉的 Windows 壁纸还原回去。</summary>
        private void DoWallPlay()
        {
            // 控制 + 还原都放后台：等子进程最多 4 s，UI 线程不能干等
            string wePath = _settings.WePath;
            Task.Run(() =>
            {
                string err;
                bool ok = WallpaperEngine.Control(wePath, "play", out err);
                if (!ok)
                {
                    Log.Write("墙纸: 播放失败 " + err);
                    Ui(() => Report(err, true));
                    return;
                }
                Ui(() => { Log.Write("墙纸: 已播放"); Report("墙纸：已播放", false); });
                System.Threading.Thread.Sleep(1500);   // 等它把桌面盖住再还原，避免闪一下
                if (DesktopFreeze.RestoreWallpaperBefore())
                    Log.Write("墙纸播放: 已还原定格前的桌面壁纸");
            });
        }

        private void DoFxToggle()
        {
            // 内置调音模式下 FxSound 根本不参与，这里再开关它只会把默认设备抢回去
            if (IsBuiltinTune())
            {
                Report("当前是内置调音模式，不用 FxSound。" +
                       (_settings.FxDsp ? "调音由 FxSound 官方 DSP（VST）处理。" : "") +
                       "要换音色请到「调音」页选预设", false, 3000);
                return;
            }
            Report("FxSound：正在切换…", false);
            string exe = _settings.FxExe;
            Task.Run(() =>
            {
                bool? cur = FxSound.PowerFromFile();
                Log.Write("FxSound 开关: 文件读到电源=" + (cur.HasValue ? (cur.Value ? "开" : "关") : "未知"));
                string err = FxSound.TogglePower(exe);
                bool? verified = FxSound.PowerFromFile();
                Log.Write("FxSound 开关结果: " + (err ?? ("实际电源=" + (verified.HasValue ? (verified.Value ? "开" : "关") : "未知"))));
                Ui(() =>
                {
                    if (err != null) Report("FxSound: " + err, true);
                    else Report("FxSound 已切换" + (verified.HasValue ? ("（现在是「" + (verified.Value ? "开" : "关") + "」）") : ""), false);
                    RefreshFx(false);
                });
            });
        }

        private void DoFxPreset(string preset)
        {
            if (string.IsNullOrEmpty(preset)) { Report("没填预设名", true); return; }

            // 内置调音模式下，"预设"这个热键项应该切我们自己的调音预设并立刻生效
            if (IsBuiltinTune())
            {
                var tp = _tunePresets.Find(x => string.Equals(x.Name, preset, StringComparison.OrdinalIgnoreCase));
                if (tp == null) tp = _tunePresets.Find(x => x.Name.IndexOf(preset, StringComparison.OrdinalIgnoreCase) >= 0);
                if (tp == null) { Report("没有找到调音预设「" + preset + "」", true); return; }

                // 找到"当前设备"对应的音频项，把它的预设改成这个，保证切设备也一致
                string dev = TuneTargetDevice();
                foreach (var it in _items)
                {
                    if (it.Type != Kind.Audio || string.IsNullOrEmpty(it.Device)) continue;
                    if (!string.Equals(it.Device, dev, StringComparison.OrdinalIgnoreCase)) continue;
                    it.FxPreset = tp.Name;
                    try { Config.Save(_configPath, _items, _settings); } catch { }
                    break;
                }
                RefreshFxDspParams(tp, "热键切预设");
                Report("调音 → " + tp.Name, false, 2400);
                return;
            }

            Report("FxSound：切到 " + preset + " …", false);
            Task.Run(() =>
            {
                string err = FxSound.SetPreset(_settings.FxExe, preset);
                Ui(() =>
                {
                    Report(err ?? ("FxSound → " + preset), err != null);
                    RefreshFx(false);
                });
            });
        }

        private void Report(string msg, bool isError, int ms = 0)
        {
            // 可能从后台线程调用（输出锁定/守护都在后台跑了）：UI 操作必须回主线程
            try
            {
                if (IsHandleCreated && InvokeRequired)
                {
                    BeginInvoke(new Action(() => Report(msg, isError, ms)));
                    return;
                }
            }
            catch { }
            if (_status != null)
            {
                _status.Text = (isError ? "●  " : "●  ") + DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
                _status.Tag = isError ? "apple:danger" : "apple:success";
                _status.ForeColor = isError ? AppleTheme.Danger : AppleTheme.Success;
            }
            // 打游戏时不弹 Toast：那是个 TopMost 窗口，在全屏游戏里出现一下就可能抢焦点/造成卡顿
            if (!_inGameMode)
                Toast.Show(msg, _settings.ShowToast, ms > 0 ? ms : (isError ? 2600 : 1000), isError);
        }
    }
}
