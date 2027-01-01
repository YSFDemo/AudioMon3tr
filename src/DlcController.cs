using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// "旋钮接管"控制器（2026-11-05 重构：**彻底不再装任何全局钩子**）。
    ///
    /// 老实现用 WH_KEYBOARD_LL + WH_MOUSE_LL：
    ///   - 键盘钩子常驻，每次按键都要回到本进程跑一遍；UI 线程一忙（音频枚举/起子进程），
    ///     钩子回不去，全机输入就被拖住 → 用户实测"鼠标划不动、按键下压没有回弹、顿一秒再跳"。
    ///   - 鼠标钩子在接管期间还会**吞掉**左键按下/滚轮，松手顺序一乱就留下"按键卡住"。
    ///
    /// 新实现：
    ///   - 按住检测：25ms 轮询 GetAsyncKeyState（纯读取，零系统影响）；
    ///   - 滚轮/拖动/右键：Raw Input（RIDEV_INPUTSINK，只监听不拦截），
    ///     所以鼠标事件照常交给系统和游戏，我们只是"顺便听到"。
    ///
    /// 代价：那个"会打字的单键"（比如 ` ）不再被吞掉了 —— 按住时系统会照常收到这个键。
    /// 换来的是整台机器的输入不再经过我们任何钩子，这个tradeoff 是用户明确要的。
    /// </summary>
    public class DlcController : IDisposable
    {
        // ---------------- Raw Input ----------------
        private const int WM_INPUT = 0x00FF;
        private const uint RID_INPUT = 0x10000003;
        private const uint RIDEV_INPUTSINK = 0x00000100;
        private const uint RIDEV_REMOVE = 0x00000001;
        private const int RIM_TYPEMOUSE = 0;

        private const ushort RI_MOUSE_LEFT_BUTTON_DOWN = 0x0001;
        private const ushort RI_MOUSE_LEFT_BUTTON_UP = 0x0002;
        private const ushort RI_MOUSE_RIGHT_BUTTON_DOWN = 0x0004;
        private const ushort RI_MOUSE_WHEEL = 0x0400;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct RAWMOUSE
        {
            [FieldOffset(0)] public ushort usFlags;
            [FieldOffset(4)] public ushort usButtonFlags;
            [FieldOffset(6)] public short usButtonData;
            [FieldOffset(8)] public uint ulRawButtons;
            [FieldOffset(12)] public int lLastX;
            [FieldOffset(16)] public int lLastY;
            [FieldOffset(20)] public uint ulExtraInformation;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct RAWINPUT
        {
            [FieldOffset(0)] public RAWINPUTHEADER header;
            [FieldOffset(24)] public RAWMOUSE mouse;   // x64: header = 4+4+8+8 = 24
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices([MarshalAs(UnmanagedType.LPArray)] RAWINPUTDEVICE[] devices,
                                                          uint numDevices, uint size);
        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr pData,
                                                   ref uint pcbSize, uint cbSizeHeader);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")]
        private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        /// <summary>只收 WM_INPUT 的隐藏窗口。</summary>
        private sealed class RawWindow : NativeWindow
        {
            internal DlcController Owner;
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_INPUT)
                {
                    try { Owner?.OnRawInput(m.LParam); } catch { }
                    return;
                }
                base.WndProc(ref m);
            }
        }

        // ---------------- 配置 ----------------
        private readonly int _wheelStep;
        private readonly int _pxPerPercent;
        private readonly bool _syncFl;
        private readonly bool _useKeys;
        private readonly int _holdMs;
        private readonly uint _vk;
        private readonly bool _needCtrl, _needAlt, _needShift;

        /// <summary>提示回调（交给主窗口用切音频同一个 Toast 卡片显示）。</summary>
        public Action<string> Notify;

        // ---------------- 状态 ----------------
        private readonly Timer _pollTimer;      // 25ms 读按键（不装钩子）
        private readonly Timer _holdTimer;
        private readonly RawWindow _rawWin;
        private bool _holding;
        private bool _enteredThisHold;
        private bool _dragging;
        private int _accumulatedPx;
        private DateTime _lastApply = DateTime.MinValue;
        private volatile bool _osdChecking;

        public bool Active { get; private set; }
        public string HotkeyText { get; private set; }

        public DlcController(string hotkeyText, int wheelStep, int pxPerPercent, bool syncFl, int holdMs, bool useKeys, Action<string> notify)
        {
            HotkeyText = hotkeyText ?? "";
            _wheelStep = Math.Max(1, Math.Min(20, wheelStep));
            _pxPerPercent = Math.Max(2, Math.Min(100, pxPerPercent));
            _syncFl = syncFl;
            _useKeys = useKeys;
            _holdMs = Math.Max(0, Math.Min(2000, holdMs));
            Notify = notify;

            var spec = HotkeyUtil.Parse(HotkeyText);
            _vk = spec.Ok ? spec.Vk : 0;
            _needCtrl = spec.Ok && (spec.Modifiers & HotkeyUtil.MOD_CONTROL) != 0;
            _needAlt = spec.Ok && (spec.Modifiers & HotkeyUtil.MOD_ALT) != 0;
            _needShift = spec.Ok && (spec.Modifiers & HotkeyUtil.MOD_SHIFT) != 0;

            _holdTimer = new Timer { Interval = _holdMs == 0 ? 1 : _holdMs };
            _holdTimer.Tick += (s, e) =>
            {
                _holdTimer.Stop();
                if (_holding && !Active) { Enter(); _enteredThisHold = true; }
            };

            // 轮询热键（25ms ≈ 40Hz，CPU 开销可以忽略，且不碰任何系统回调）
            _pollTimer = new Timer { Interval = 25 };
            _pollTimer.Tick += (s, e) => { try { PollTick(); } catch { } };
            _pollTimer.Start();

            // Raw Input 监听窗口（只监听，不拦截）
            _rawWin = new RawWindow { Owner = this };
            var cp = new CreateParams { Caption = "AudioMon3tr.DlcRawInput", X = 0, Y = 0, Width = 0, Height = 0, Style = 0 };
            _rawWin.CreateHandle(cp);
            InstallRawInput();

            if (_vk == 0) Log.Write("DLC: 热键写法解析失败 [" + HotkeyText + "]，旋钮接管不会生效");
        }

        private void InstallRawInput()
        {
            try
            {
                var dev = new RAWINPUTDEVICE
                {
                    usUsagePage = 0x01,          // Generic Desktop
                    usUsage = 0x02,              // Mouse
                    dwFlags = RIDEV_INPUTSINK,   // 没焦点也收
                    hwndTarget = _rawWin.Handle
                };
                bool ok = RegisterRawInputDevices(new[] { dev }, 1,
                                                  (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
                if (!ok) Log.Write("DLC: 注册 Raw Input 失败 err=" + Marshal.GetLastWin32Error() + "（滚轮调音会不可用）");
            }
            catch (Exception ex) { Log.Write("DLC: 注册 Raw Input 异常 " + ex.Message); }
        }

        private void UninstallRawInput()
        {
            try
            {
                var dev = new RAWINPUTDEVICE
                {
                    usUsagePage = 0x01,
                    usUsage = 0x02,
                    dwFlags = RIDEV_REMOVE,
                    hwndTarget = IntPtr.Zero
                };
                RegisterRawInputDevices(new[] { dev }, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
            }
            catch { }
        }

        // ---------------- 进入 / 退出 ----------------
        public void Enter()
        {
            if (Active) return;
            Active = true;
            _dragging = false;
            _accumulatedPx = 0;
            if (Notify != null) Notify("已接管旋钮 · 滚轮调音量，松开热键退出");
            EnsureFluentOsdAsync();
            Log.Write("DLC: 接管开始，音量=" + Volume.Get() + "%");
        }

        public void Exit()
        {
            if (!Active) return;
            Active = false;
            _dragging = false;
            if (Notify != null) Notify("已退出旋钮接管");
            Log.Write("DLC: 接管结束，音量=" + Volume.Get() + "%");
        }

        // ---------------- 按住检测（轮询，无钩子） ----------------
        private void PollTick()
        {
            if (_vk == 0) return;
            bool down = (GetAsyncKeyState((int)_vk) & 0x8000) != 0;

            if (down)
            {
                if (!_holding && ModifiersMatch())
                {
                    _holding = true;
                    _enteredThisHold = false;
                    if (Active) { /* 已经在接管里 */ }
                    else if (_holdMs <= 0) { Enter(); _enteredThisHold = true; }
                    else { _holdTimer.Interval = _holdMs; _holdTimer.Start(); }
                }
            }
            else if (_holding)
            {
                _holding = false;
                _holdTimer.Stop();
                if (Active) Exit();
            }
        }

        private bool ModifiersMatch()
        {
            bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
            bool alt = (GetAsyncKeyState(0x12) & 0x8000) != 0;
            bool shift = (GetAsyncKeyState(0x10) & 0x8000) != 0;
            return ctrl == _needCtrl && alt == _needAlt && shift == _needShift;
        }

        // ---------------- Raw Input：滚轮 / 拖动 / 右键 ----------------
        private void OnRawInput(IntPtr hRawInput)
        {
            if (!Active) return;       // 不接管时什么都不做（连解码都省了）
            try
            {
                uint size = 0;
                uint hdrSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
                GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, hdrSize);
                if (size == 0 || size > 1024) return;

                IntPtr buf = Marshal.AllocHGlobal((int)size);
                try
                {
                    uint got = GetRawInputData(hRawInput, RID_INPUT, buf, ref size, hdrSize);
                    if (got != size) return;
                    var ri = (RAWINPUT)Marshal.PtrToStructure(buf, typeof(RAWINPUT));
                    if (ri.header.dwType != RIM_TYPEMOUSE) return;
                    HandleRawMouse(ref ri.mouse);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch (Exception ex) { Log.Write("DLC raw input 异常: " + ex.Message); }
        }

        private void HandleRawMouse(ref RAWMOUSE m)
        {
            ushort flags = m.usButtonFlags;

            if ((flags & RI_MOUSE_WHEEL) != 0)
            {
                _lastApply = DateTime.MinValue;      // 滚轮不受节流
                ApplyDelta((m.usButtonData > 0 ? 1 : -1) * _wheelStep);
            }
            if ((flags & RI_MOUSE_LEFT_BUTTON_DOWN) != 0)
            {
                _dragging = true;
                _accumulatedPx = 0;
            }
            if ((flags & RI_MOUSE_LEFT_BUTTON_UP) != 0) _dragging = false;
            if ((flags & RI_MOUSE_RIGHT_BUTTON_DOWN) != 0) { Exit(); return; }

            if (_dragging && m.lLastY != 0)
            {
                // 原始输入是相对位移：鼠标往上 = 负值，所以取反后"往上=加音量"
                _accumulatedPx += -m.lLastY;
                while (Math.Abs(_accumulatedPx) >= _pxPerPercent)
                {
                    int sign = _accumulatedPx > 0 ? 1 : -1;
                    _accumulatedPx -= sign * _pxPerPercent;
                    ApplyDelta(sign);
                }
            }
        }

        // ---------------- FluentFlyout 音量条 ----------------
        private static bool FluentOsdVisible()
        {
            try
            {
                IntPtr h = FindWindow(null, "VolumeMixerWindow");
                return h != IntPtr.Zero && IsWindowVisible(h);
            }
            catch { return false; }
        }

        /// <summary>后台去把 FluentFlyout 的音量条叫出来（不阻塞任何输入）。</summary>
        private void EnsureFluentOsdAsync()
        {
            if (!_syncFl || _osdChecking) return;
            if (FluentOsdVisible()) return;
            _osdChecking = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (FluentOsdVisible()) return;
                    int before = Volume.Get();
                    if (before < 0) return;
                    bool up = before < 100;
                    byte vk = (byte)(up ? 0xAF : 0xAE);
                    keybd_event(vk, 0, 0, UIntPtr.Zero);
                    System.Threading.Thread.Sleep(18);
                    keybd_event(vk, 0, 2, UIntPtr.Zero);
                    System.Threading.Thread.Sleep(25);
                    Volume.Set(before);          // 立刻恢复，听不出跳
                }
                catch (Exception ex) { Log.Write("DLC: 唤起音量条失败 " + ex.Message); }
                finally { _osdChecking = false; }
            });
        }

        // ---------------- 音量 ----------------
        private void ApplyDelta(int delta)
        {
            if (delta == 0) return;
            if ((DateTime.Now - _lastApply).TotalMilliseconds < 10) return;
            _lastApply = DateTime.Now;

            if (_useKeys)
            {
                // 走 FluentFlyout 自己的音量键路径：它自己的处理函数会同步刷新音量条，跟原版一样跟手。
                // 系统音量键一步是 2%，所以按 2% 折算次数。
                int presses = Math.Max(1, (int)Math.Round(Math.Abs(delta) / 2.0));
                byte vk = (byte)(delta > 0 ? 0xAF : 0xAE);
                for (int i = 0; i < presses; i++)
                {
                    keybd_event(vk, 0, 0, UIntPtr.Zero);
                    keybd_event(vk, 0, 2, UIntPtr.Zero);
                }
                return;
            }

            int cur = Volume.Get();
            if (cur < 0) return;
            int target = Math.Max(0, Math.Min(100, cur + delta));
            if (target == cur) return;
            if (!FluentOsdVisible()) EnsureFluentOsdAsync();
            Volume.Set(target);
        }

        public void Dispose()
        {
            try { Exit(); } catch { }
            try { _pollTimer.Stop(); _pollTimer.Dispose(); } catch { }
            try { _holdTimer.Stop(); _holdTimer.Dispose(); } catch { }
            try { UninstallRawInput(); } catch { }
            try { if (_rawWin != null && _rawWin.Handle != IntPtr.Zero) _rawWin.DestroyHandle(); } catch { }
        }
    }
}
