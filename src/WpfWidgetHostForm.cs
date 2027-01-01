using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Interaction;
using FluentFlyout.Models;
using Point = System.Drawing.Point;

namespace AudioMon3tr
{
    /// <summary>
    /// 内置 FluentFlyout 任务栏小组件的宿主。
    /// 用独立 STA 线程跑一个真正的 WPF 顶层窗（AllowsTransparency，无边框），
    /// 这样小组件本身是透明的（不再是 WinForms 宿主那块黑底），也不占任务栏格子。
    /// 定位：贴任务栏上、系统托盘（^ / 时钟那一块）的左边，垂直居中。
    /// </summary>
    internal sealed class WpfWidgetHostForm : IDisposable
    {
        private static WpfWidgetHostForm _instance;
        private readonly WidgetSettings _settings;
        private readonly ManualResetEventSlim _ready = new ManualResetEventSlim(false);
        private readonly ManualResetEventSlim _closedSignal = new ManualResetEventSlim(false);

        private WidgetHost _host;
        private Window _window;
        private Dispatcher _dispatcher;
        private volatile bool _disposed;
        private volatile bool _closed;
        private int _placing;
        private IntPtr _hwnd;

        /// <summary>点「播放/暂停/上一首/下一首」时回调给主窗体。</summary>
        public event Action<string> ActionRequested;   // "playpause" / "next" / "prev"
        public event Action SettingsRequested;

        public static WpfWidgetHostForm Instance => _instance ?? (_instance = new WpfWidgetHostForm());

        public bool IsDisposed => _disposed;

        public WpfWidgetHostForm()
        {
            _instance = this;
            Active = this;

            _settings = new WidgetSettings
            {
                FontFamily = "Microsoft YaHei UI",
                FlowDirection = System.Windows.FlowDirection.LeftToRight,
                AccentColor = System.Windows.Media.Color.FromRgb(0x4C, 0xC2, 0xFF),
                // 不再强制浅色：窗口透明后让控件跟随系统浅色/深色主题（浅色任务栏用深色字）
                ForegroundColor = null,
                ShowAlbumArt = true,
                TaskbarWidgetControlsEnabled = true,
                TaskbarWidgetControlsPosition = 1,
                TaskbarWidgetAnimated = true,
                TaskbarWidgetScrollingEnabled = true,
                TaskbarWidgetScrollingTextSpeed = 30,
                TaskbarWidgetBackgroundBlur = false,
                TaskbarWidgetShowPauseOverlay = true,
                TaskbarVisualizerEnabled = false,
                TaskbarVisualizerBarCount = 10,
                TaskbarVisualizerPosition = 1,
                AnimationDurationMs = 250,
            };

            var thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Name = "WpfWidgetHost",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _ready.Wait(5000);
        }

        /// <summary>WPF 线程主体：建 Application/主题/宿主/透明窗，然后跑 Dispatcher。</summary>
        private void ThreadMain()
        {
            try
            {
                // Application 只能有一个：在本线程建（主题资源也在本线程合并，避免跨线程 Freezable）。
                WidgetHost.EnsureWpfApplication();

                _host = new WidgetHost(_settings) { DpiScale = 1.0 };
                _host.PlayPauseRequested += (s, e) => Fire("playpause");
                _host.NextRequested += (s, e) => Fire("next");
                _host.PreviousRequested += (s, e) => Fire("prev");
                _host.SettingsRequested += (s, e) => SettingsRequested?.Invoke();
                _host.MediaFlyoutRequested += (s, e) => Fire("flyout");
                _host.OpenMediaPlayerRequested += (s, e) => Fire("openplayer");

                _window = new Window
                {
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Background = System.Windows.Media.Brushes.Transparent,
                    ShowInTaskbar = false,
                    Topmost = true,
                    ResizeMode = ResizeMode.NoResize,
                    ShowActivated = false,
                    Focusable = false,
                    SizeToContent = SizeToContent.Manual,
                    Content = _host,
                };
                _window.SourceInitialized += (s, e) => ApplyExStyle();
                _window.SizeChanged += (s, e) => SchedulePlace();
                _window.Closed += (s, e) => OnWindowClosed();
                _window.Loaded += (s, e) => { SyncSizeAndPlace(); };
                _host.SizeChanged += (s, e) => SchedulePlace();

                // 先按内容尺寸定窗口大小，再 Show（避免 800x600 首帧）
                try { _host.RefreshSize(); } catch { }
                _window.Width = double.IsNaN(_host.Width) || _host.Width <= 0 ? 420 : _host.Width;
                _window.Height = double.IsNaN(_host.Height) || _host.Height <= 0 ? 40 : _host.Height;

                _dispatcher = Dispatcher.CurrentDispatcher;
                _ready.Set();
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                Log.Write("WPF 小组件线程异常: " + ex.Message);
                _ready.Set();
                _closed = true;
                _closedSignal.Set();
            }
        }

        private void Fire(string key)
        {
            try
            {
                var handler = GlobalActionHandler;
                if (handler != null) handler(key);
                else ActionRequested?.Invoke(key);
            }
            catch (Exception ex) { Log.Write("WPF 小组件点击处理失败: " + ex.Message); }
        }

        private void ApplyExStyle()
        {
            try
            {
                var hwnd = new WindowInteropHelper(_window).Handle;
                if (hwnd == IntPtr.Zero) return;
                _hwnd = hwnd;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                SetWindowLong(hwnd, GWL_EXSTYLE, ex);
            }
            catch { }
        }

        private void OnWindowClosed()
        {
            _closed = true;
            _disposed = true;
            if (Active == this) { Active = null; FeedEnabled = false; }
            _closedSignal.Set();
            try { Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); } catch { }
        }

        /// <summary>显示小组件（放到任务栏托盘左侧）。</summary>
        public void Show()
        {
            if (_disposed || _dispatcher == null) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_closed || _window == null) return;
                    if (!_window.IsVisible) _window.Show();
                    // WPF 会在首次 Show 时把 MinWidth/MinHeight 改成内容期望值（这里会变成 460x320），
                    // 导致窗口缩不下来/拖不动；每次 Show 后都清零，尺寸由 SetWindowPos 精确控制。
                    _window.MinWidth = 0; _window.MinHeight = 0;
                    SyncSizeAndPlace();
                }));
            }
            catch { }
        }

        /// <summary>隐藏小组件（还留着窗口，方便再 Show）。</summary>
        public void Hide()
        {
            if (_dispatcher == null || _closed) return;
            try { _dispatcher.BeginInvoke(new Action(() => { if (_window != null && _window.IsVisible) _window.Hide(); })); }
            catch { }
        }

        /// <summary>关闭并结束 WPF 线程（之后实例不可再用）。</summary>
        public void Close()
        {
            if (_dispatcher == null) { _closedSignal.Set(); return; }
            try { _dispatcher.BeginInvoke(new Action(() => { try { _window?.Close(); } catch { } })); }
            catch { }
        }

        public void Dispose()
        {
            Close();
            try { _closedSignal.Wait(1500); } catch { }
        }

        /// <summary>喂一条媒体信息（任意线程；cover 可为 null）。</summary>
        public void Feed(string title, string artist, BitmapImage cover,
                         WidgetPlaybackStatus status, WidgetPlaybackControls controls)
        {
            if (_host == null || _dispatcher == null || _closed) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    try { _host.SetMediaInfo(title ?? "", artist ?? "", cover, status, controls); }
                    catch { }
                }));
            }
            catch { }
        }

        public void FeedStopped()
        {
            if (_host == null || _dispatcher == null || _closed) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    try { _host.SetMediaStopped(); }
                    catch { }
                }));
            }
            catch { }
        }

        /// <summary>把窗口放到任务栏托盘（^ / 时钟）左侧、垂直居中。</summary>
        public void PlaceAboveTaskbar()
        {
            if (_dispatcher == null || _closed) return;
            try { _dispatcher.BeginInvoke(new Action(SyncSizeAndPlace)); } catch { }
        }

        private void SchedulePlace()
        {
            if (_dispatcher == null || _closed || _window == null || !_window.IsVisible) return;
            if (Interlocked.Exchange(ref _placing, 1) == 1) return;
            try
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    Interlocked.Exchange(ref _placing, 0);
                    SyncSizeAndPlace();
                }), DispatcherPriority.Background);
            }
            catch { Interlocked.Exchange(ref _placing, 0); }
        }

        /// <summary>让窗口尺寸跟着 WidgetHost 走（不使用 SizeToContent，避免首帧尺寸错）。</summary>
        private void SyncSizeAndPlace()
        {
            if (_window == null || _closed) return;
            try
            {
                _host.RefreshSize();
                _window.SizeToContent = SizeToContent.Manual;
                _window.Width = _host.Width; _window.Height = _host.Height;
                _window.UpdateLayout();
                PlaceNow();
            }
            catch { }
        }

        private void PlaceNow()
        {
            if (_window == null || _closed || !_window.IsVisible) return;
            try
            {
                // 当前显示器 DPI（WPF 线程）
                double dpi = 1.0;
                var src = PresentationSource.FromVisual(_window);
                if (src?.CompositionTarget != null) dpi = src.CompositionTarget.TransformToDevice.M11;
                if (Math.Abs(_host.DpiScale - dpi) > 0.01)
                {
                    _host.DpiScale = dpi;
                    try { _host.RefreshSize(); } catch { }
                }
                _window.UpdateLayout();

                var hwnd = new WindowInteropHelper(_window).Handle;
                if (hwnd == IntPtr.Zero) return;
                // 直接按 WidgetHost 的 DIP 尺寸换算成像素，用 SetWindowPos 落尺寸+位置。
                // （WPF Window 的 Width/Height 在无边框+透明窗口上不可靠，这里绕开它。）
                int pw = (int)Math.Round((_host.Width > 0 ? _host.Width : 420) * dpi);
                int ph = (int)Math.Round((_host.Height > 0 ? _host.Height : 40) * dpi);
                if (pw <= 0 || ph <= 0) return;

                Point pos = ComputePosition(pw, ph);
                SetWindowPos(hwnd, HWND_TOPMOST, pos.X, pos.Y, pw, ph,
                             SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            catch { }
        }

        /// <summary>任务栏托盘左侧（物理像素）。</summary>
        private static Point ComputePosition(int w, int h)
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            RECT tb;
            if (taskbar != IntPtr.Zero && GetWindowRect(taskbar, out tb) && tb.R > tb.L && tb.B > tb.T)
            {
                bool horizontal = (tb.R - tb.L) >= (tb.B - tb.T);
                if (horizontal)
                {
                    // 系统托盘（^ 与时钟所在）—— 放到它左边
                    IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
                    RECT tr;
                    int rightLimit = tb.R;
                    if (tray != IntPtr.Zero && GetWindowRect(tray, out tr) && tr.R > tr.L)
                        rightLimit = tr.L;
                    int x = rightLimit - w - 6;
                    int y = tb.T + (tb.B - tb.T - h) / 2;
                    if (x < tb.L) x = tb.L;
                    return new Point(x, y);
                }
                else
                {
                    int x = tb.L + (tb.R - tb.L - w) / 2;
                    int y = tb.B - h - 6;
                    return new Point(x, y);
                }
            }
            // 兜底：主屏工作区右下角
            var wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            return new Point(wa.Right - w - 8, wa.Bottom - h - 4);
        }

        /// <summary>鼠标是否停在小组件窗口上（全局滚轮钩子用）。</summary>
        public bool CursorInside()
        {
            try
            {
                if (_hwnd == IntPtr.Zero || !IsWindowVisible(_hwnd)) return false;
                POINT p; if (!GetCursorPos(out p)) return false;
                RECT r; if (!GetWindowRect(_hwnd, out r)) return false;
                return p.X >= r.L && p.X <= r.R && p.Y >= r.T && p.Y <= r.B;
            }
            catch { return false; }
        }

        /// <summary>滚轮调系统主音量（每格 ±2%，和 FluentFlyout/自绘小组件一致）。</summary>
        public bool HandleWheel(int delta)
        {
            try
            {
                int cur = AudioEndpoints.GetMasterVolume();
                if (cur < 0) cur = 50;
                int next = Math.Max(0, Math.Min(100, cur + (delta > 0 ? 2 : -2)));
                if (next != cur) AudioEndpoints.SetMasterVolume(next);
                if (next != cur) Log.Write("WPF 小组件滚轮: 音量 → " + next + "%");
                return true;
            }
            catch { return false; }
        }

        // ---------- 与内置任务栏控件的联动（真实媒体数据 / 播放控制） ----------

        /// <summary>当前显示中的 WPF 小组件（没有=null）。</summary>
        public static WpfWidgetHostForm Active { get; private set; }

        /// <summary>true 时内置控件的轮询会把媒体信息转发到这里。</summary>
        public static bool FeedEnabled = false;

        /// <summary>主窗体把「播放/暂停/上一首/下一首」的回调挂到这里。</summary>
        public static Action<string> GlobalActionHandler;

        /// <summary>由内置控件（TaskbarWidget 的轮询）每拍调用：把 SMTC 的标题/歌手/封面喂给 WPF 小组件。</summary>
        public static void PushNowPlaying(NowPlaying np, System.Drawing.Image art)
        {
            if (!FeedEnabled) return;
            var form = Active;
            if (form == null || form.IsDisposed) return;
            try
            {
                if (np == null || string.IsNullOrEmpty(np.Title)) { form.FeedStopped(); return; }
                bool playing = (np.Status ?? "").IndexOf("Playing", StringComparison.OrdinalIgnoreCase) >= 0;
                form.Feed(np.Title, np.Artist,
                          ToBitmapImage(art),
                          playing ? WidgetPlaybackStatus.Playing : WidgetPlaybackStatus.Paused,
                          WidgetPlaybackControls.All);
            }
            catch (Exception ex) { Log.Write("WPF 小组件喂数据失败: " + ex.Message); }
        }

        private static BitmapImage ToBitmapImage(System.Drawing.Image art)
        {
            if (art == null) return null;
            try
            {
                using (var ms = new System.IO.MemoryStream())
                {
                    art.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    ms.Position = 0;
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.StreamSource = ms;
                    img.EndInit();
                    img.Freeze();
                    return img;
                }
            }
            catch { return null; }
        }

        /// <summary>把本地图片路径读成 BitmapImage（后台线程读文件、UI 线程用）。</summary>
        public static BitmapImage LoadCover(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        /// <summary>演示：显示 8 秒示例数据后自动关闭（用于 --wpf-widget-demo）。</summary>
        public void ShowDemo()
        {
            Show();
            Feed("花海", "周杰伦", null, WidgetPlaybackStatus.Playing, WidgetPlaybackControls.All);
            if (_dispatcher != null)
            {
                try
                {
                    var timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromMilliseconds(8000) };
                    timer.Tick += (s, e) => { timer.Stop(); Close(); };
                    timer.Start();
                }
                catch { }
            }
            _closedSignal.Wait(15000);
        }

        // ---------- Win32 ----------

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int L, T, R, B; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string title);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr child, string cls, string title);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr h, out RECT r);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr h, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr h, int index, int value);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT p);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr h);
    }
}
