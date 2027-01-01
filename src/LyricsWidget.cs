using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// 任务栏歌词条：一条贴着任务栏的窄条，显示「♪ 歌名 - 歌手 ｜ 当前歌词」。
    /// 鼠标滚轮在它上面 → 调系统音量；按住拖动 → 换位置；双击 → 只显示歌名/关闭。
    /// Win11 已经不支持传统 Deskband（任务栏工具栏），所以用无边框置顶窗口模拟。
    /// </summary>
    internal sealed class LyricsWidget : Form
    {
        private readonly Timer _timer = new Timer { Interval = 700 };
        private Label _lbl;
        private string _lastKey = "";
        private List<LyricLine> _lines = new List<LyricLine>();
        private NowPlaying _np = new NowPlaying();
        private long _posBaseMs;
        private DateTime _posStamp = DateTime.MinValue;
        private bool _loading;
        private int _volumeFlash;      // 调音量后短暂显示音量
        private DateTime _volumeStamp = DateTime.MinValue;

        public event Action<int, int> Moved;   // 拖动后回报位置（供保存）

        public LyricsWidget()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(24, 24, 28);
            Opacity = 0.92;
            Height = 26;
            Width = 460;
            Padding = new Padding(0);

            _lbl = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.FromArgb(235, 235, 240),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular),
                AutoEllipsis = true,
                Padding = new Padding(8, 0, 8, 0),
                Text = "♪ 等待播放…"
            };
            Controls.Add(_lbl);

            // 拖动
            MouseDown += OnDown;
            _lbl.MouseDown += OnDown;
            MouseMove += OnMove;
            _lbl.MouseMove += OnMove;
            MouseUp += OnUp;
            _lbl.MouseUp += OnUp;
            DoubleClick += (s, e) => CycleMode();
            _lbl.DoubleClick += (s, e) => CycleMode();

            _timer.Tick += async (s, e) => await PollAsync();
        }

        private bool _dragging;
        private Point _dragStart;
        private Point _formStart;

        private void OnDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragStart = Cursor.Position;
            _formStart = Location;
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            var p = Cursor.Position;
            Location = new Point(_formStart.X + (p.X - _dragStart.X), _formStart.Y + (p.Y - _dragStart.Y));
        }

        private void OnUp(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            Moved?.Invoke(Location.X, Location.Y);
            ClampToScreen();
        }

        private int _mode;    // 0=歌词 1=只有歌名 2=隐藏歌词
        private void CycleMode()
        {
            _mode = (_mode + 1) % 3;
            if (_mode == 2) { Hide(); return; }
            if (!Visible) Show();
            _lastKey = "";
            UpdateText();
        }

        private void ClampToScreen()
        {
            var wa = Screen.FromControl(this).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(Location.X, wa.Right - Width));
            int y = Math.Max(wa.Top, Math.Min(Location.Y, wa.Bottom - Height));
            Location = new Point(x, y);
        }

        /// <summary>贴着当前屏幕工作区右下角（任务栏上方）。</summary>
        public void DockBottomRight()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 6);
        }

        public void StartPolling()
        {
            _timer.Start();
            _ = PollAsync();
        }

        public void StopPolling() { _timer.Stop(); }

        private async Task PollAsync()
        {
            if (_loading) return;
            _loading = true;
            try
            {
                _np = await MediaProbe.GetNowPlayingAsync();

                // 换歌 → 重新取歌词
                string key = _np.Title + "\u0001" + _np.Artist;
                if (key != _lastKey && !string.IsNullOrEmpty(_np.Title))
                {
                    _lastKey = key;
                    _lines = new List<LyricLine>();
                    UpdateText();
                    var lines = await LyricStore.GetAsync(_np.Title, _np.Artist, _np.DurationMs);
                    if (key == _lastKey) { _lines = lines; UpdateText(); }
                }

                // 位置：SMTC 的时间戳 + 本地已过时间（避免每次都要读）
                _posBaseMs = _np.PositionMs;
                _posStamp = DateTime.UtcNow;
                UpdateText();
            }
            catch { }
            finally { _loading = false; }
        }

        private void UpdateText()
        {
            if (_volumeFlash > 0)
            {
                _lbl.Text = "🔊 音量 " + _volumeFlash + "%";
                return;
            }

            if (string.IsNullOrEmpty(_np.Title))
            {
                _lbl.Text = "♪ 等待播放…";
                return;
            }

            string head = "♪ " + _np.Title;
            if (!string.IsNullOrEmpty(_np.Artist)) head += " - " + _np.Artist;

            if (_mode == 1 || _lines.Count == 0)
            {
                _lbl.Text = head;
                return;
            }

            long pos = _posBaseMs;
            if (_posStamp != DateTime.MinValue && _np.Status == "Playing")
                pos += (long)(DateTime.UtcNow - _posStamp).TotalMilliseconds;

            int idx = LyricStore.IndexAt(_lines, pos);
            string line = idx >= 0 ? _lines[idx].Text : "";
            if (string.IsNullOrEmpty(line))
            {
                // 还没到第一句：显示下一句作提示
                line = _lines.Count > 0 ? _lines[Math.Min(0, _lines.Count - 1)].Text : "";
            }
            _lbl.Text = string.IsNullOrEmpty(line) ? head : (head + "   ｜   " + line);
        }

        /// <summary>滚轮调音量（由全局钩子调用）。返回 true 表示已处理。</summary>
        public bool HandleWheel(int delta)
        {
            try
            {
                int cur = AudioEndpoints.GetMasterVolume();
                if (cur < 0) cur = 50;
                int next = cur + (delta > 0 ? 2 : -2);
                if (next < 0) next = 0;
                if (next > 100) next = 100;
                if (next == cur) return true;
                AudioEndpoints.SetMasterVolume(next);
                _volumeFlash = next;
                _volumeStamp = DateTime.UtcNow;
                UpdateText();
                var t = new Timer { Interval = 1200 };
                t.Tick += (s, e) => { t.Stop(); t.Dispose(); _volumeFlash = 0; UpdateText(); };
                t.Start();
                return true;
            }
            catch { return false; }
        }

        /// <summary>鼠标是否在这个窗口上（供全局钩子判断）。</summary>
        public bool CursorInside()
        {
            if (!Visible) return false;
            var p = Cursor.Position;
            return p.X >= Left && p.X <= Right && p.Y >= Top && p.Y <= Bottom;
        }

        // 不抢焦点：否则点一下任务栏/其它窗口会失焦，滚轮也收不到
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW（不在 Alt+Tab 里）
                return cp;
            }
        }
    }
}

namespace AudioMon3tr
{
    /// <summary>
    /// 全局鼠标滚轮钩子：悬浮条是不抢焦点窗口，收不到正常的滚轮消息，
    /// 所以用 WH_MOUSE_LL 监听，指针落在条上就拿来调音量。
    /// </summary>
    internal sealed class WheelHook : IDisposable
    {
        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public int ptX;
            public int ptY;
            public int mouseData;
            public int flags;
            public int time;
            public IntPtr dwExtraInfo;
        }

        private const int WH_MOUSE_LL = 14;
        private const int WM_MOUSEWHEEL = 0x020A;

        private IntPtr _hook = IntPtr.Zero;
        private readonly LowLevelMouseProc _proc;   // 必须保留引用，否则被 GC
        private readonly Func<int, bool> _onWheel;

        public WheelHook(Func<int, bool> onWheel)
        {
            _onWheel = onWheel;
            _proc = HookProc;
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        }

        private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEWHEEL)
                {
                    var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    int delta = (short)((info.mouseData >> 16) & 0xFFFF);
                    if (_onWheel != null && _onWheel(delta)) return (IntPtr)1;   // 吃掉，不让别的窗口滚
                }
            }
            catch { }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        }
    }
}
