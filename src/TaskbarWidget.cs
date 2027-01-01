using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// 任务栏小组件（对标 FluentFlyout 的 TaskbarWidget）：
    ///   [封面] [歌名（截断）] [⏮ ⏸ ⏭] [跳动的音频波浪]
    ///
    /// 关键：用 UpdateLayeredWindow 做**逐像素透明**（WinForms 的 TransparencyKey 会把
    /// 文字抗锯齿边缘染色，用不了）。窗口是顶层 + TopMost，压在任务栏上方；
    /// 不再 SetParent 到任务栏 —— 那样会被 Explorer 自己的天气/托盘内容盖住。
    /// </summary>
    internal sealed class TaskbarWidget : Form
    {
        // ---------- Win32 ----------
        [DllImport("user32.dll")] private static extern IntPtr FindWindow(string cls, string win);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr child, string cls, string win);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey,
            ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after,
            int x, int y, int cx, int cy, uint flags);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_NOACTIVATE2 = 0x0010;

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int ULW_ALPHA = 2;
        private const byte AC_SRC_ALPHA = 1;

        // ---------- 外观 ----------
        private static readonly Color TextFg = Color.FromArgb(245, 245, 248);
        private static readonly Color Accent = Color.FromArgb(0x2B, 0xD4, 0xA8);
        private static readonly Color ChipBg = Color.FromArgb(38, 30, 30, 34);   // 很淡的圆角底

        // ---------- 状态 ----------
        private readonly AudioVisualizer _viz = new AudioVisualizer();
        private readonly float[] _levels = new float[AudioVisualizer.Bars];
        private Bitmap _canvas;
        private Graphics _g;
        private readonly Timer _vizTimer;
        private readonly Timer _pollTimer;
        private readonly Timer _topTimer;
        private NowPlaying _np = new NowPlaying();
        private Image _art;
        private bool _busy;
        private string _lastKey = "";
        private int _vizFrames;
        private Rectangle _rPrev, _rPlay, _rNext;
        private bool _hoverPlay, _hoverPrev, _hoverNext;

        // 设置
        public int PositionMode = 2;     // 0=左 1=中 2=右
        public bool OnTaskbar = true;    // true=贴进任务栏；false=浮在任务栏上方
        public int BarWidth = 420;
        public bool ShowControls = true;
        public bool ShowVisualizer = true;
        public bool Blur = true;
        public string TitleOverride = null;
        public int OpacityPercent = 100;   // 0~100
        public int OffsetX = 0;            // 正=往左，负=往右挤（相对托盘）
        public int WaveWidth = 78;
        public bool ControlsRight = false;
        public bool PauseOverlay = false;
        public bool FixedWidth = false;     // 兼容旧设置（宽度始终用 BarWidth）
        public bool ScrollTitle = false;    // 现在改为截断显示，不再滚动
        public bool HideWhenIdle = false;   // 没在播放就整个隐藏

        /// <summary>
        /// 挂起（打游戏时用）：停掉 40ms 重绘、900ms 抢顶层、1.2s 媒体轮询，并把窗口藏起来。
        /// 为什么需要：这几样在独占全屏游戏里会造成周期性掉帧/鼠标被抢 —— 用户实测"每隔几秒画面锁一下、
        /// 鼠标跳一下"。游戏期间我们彻底静音，退出再恢复。
        /// </summary>
        public void SetSuspended(bool on)
        {
            if (on == _suspended) return;
            _suspended = on;
            try
            {
                if (on)
                {
                    _wasVisible = Visible;
                    StopPolling();
                    Hide();
                }
                else
                {
                    // 只有挂起前本来就在显示，才恢复（避免把"用户关掉的小组件"又弹出来）
                    if (_wasVisible) { Show(); StartPolling(); }
                }
            }
            catch { }
        }

        private bool _suspended;
        private bool _wasVisible;

        /// <summary>应用设置并重新定位/重绘。</summary>
        public void ApplyOptions()
        {
            try
            {
                DockToTaskbar();
                Render();
            }
            catch { }
        }

        public TaskbarWidget()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            Size = new Size(420, 40);
            SetStyle(ControlStyles.Opaque, true);

            NewCanvas();
            _vizTimer = new Timer { Interval = 40 };
            _vizTimer.Tick += (s, e) => { if (!_suspended && Visible) Render(); };

            _topTimer = new Timer { Interval = 900 };
            _topTimer.Tick += (s, e) => KeepTopmost();

            _pollTimer = new Timer { Interval = 1200 };
            _pollTimer.Tick += async (s, e) => await RefreshAsync();

            MouseDown += OnDown;
            MouseMove += OnMove;
            MouseUp += (s, e) => { _dragging = false; };
            MouseLeave += (s, e) => { _hoverPlay = _hoverPrev = _hoverNext = false; Cursor = Cursors.Default; };
        }

        /// <summary>把窗口重新顶到最前（任务栏是 topmost，会被它压住）。</summary>
        private void KeepTopmost()
        {
            try
            {
                if (!Visible) return;
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE2);
            }
            catch { }
        }

        private void NewCanvas()
        {
            try { _g?.Dispose(); _canvas?.Dispose(); } catch { }
            _canvas = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppArgb);
            _g = Graphics.FromImage(_canvas);
            _g.SmoothingMode = SmoothingMode.AntiAlias;
            // 必须是灰度抗锯齿：ClearType 是给"不透明底"设计的，画在透明层上会算出
            // 一圈红蓝彩边 + 半透明晕影，看上去就是"字体糊成马赛克"（实测截图确认）。
            _g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        // ---------- 定位 ----------
        public void DockToTaskbar()
        {
            try
            {
                IntPtr tb = FindWindow("Shell_TrayWnd", null);
                int barLeft, barRight, barTop, barH;
                RECT r;
                if (tb != IntPtr.Zero && GetWindowRect(tb, out r))
                {
                    barLeft = r.L; barRight = r.R; barTop = r.T; barH = r.B - r.T;
                }
                else
                {
                    var wa = Screen.PrimaryScreen.Bounds;
                    barLeft = wa.Left; barRight = wa.Right; barTop = wa.Bottom - 48; barH = 48;
                }

                Width = Math.Max(240, BarWidth);
                Height = Math.Max(26, barH - 6);
                NewCanvas();

                // 右贴靠时：找托盘窗口（TrayNotifyWnd），紧贴它左边
                int trayLeft = -1;
                try
                {
                    if (tb != IntPtr.Zero)
                    {
                        IntPtr tray = FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null);
                        RECT tr;
                        if (tray != IntPtr.Zero && GetWindowRect(tray, out tr)) trayLeft = tr.L;
                    }
                }
                catch { }

                int x;
                if (PositionMode == 0) x = barLeft + 12;
                else if (PositionMode == 1) x = barLeft + (barRight - barLeft - Width) / 2;
                else if (trayLeft > 0) x = trayLeft - Width - 6 - OffsetX;  // 紧贴托盘左边 + 自定义偏移
                else x = barRight - Width - 300;                      // 兜底
                int y = OnTaskbar ? (barTop + (barH - Height) / 2) : (barTop - Height - 10);
                Location = new Point(x, y);
                Render();
            }
            catch { }
        }

        // ---------- 渲染 ----------
        private void Render()
        {
            try
            {
                if (_canvas == null) NewCanvas();
                var g = _g;
                g.Clear(Color.Transparent);

                // 底色只在勾了"背景底色"时画；不勾就是**完全透明**（文字/封面直接浮在壁纸上）
                if (Blur)
                {
                    using (var path = Round(new Rectangle(0, 0, Width - 1, Height - 1), Height / 2))
                    using (var br = new SolidBrush(ChipBg))
                        g.FillPath(br, path);
                }
                if (PauseOverlay && _np.Status != "Playing")
                {
                    using (var path = Round(new Rectangle(0, 0, Width - 1, Height - 1), Height / 2))
                    using (var br = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
                        g.FillPath(br, path);
                }

                int pad = 5;
                int artSize = Height - pad * 2;
                var rArt = new Rectangle(pad, pad, artSize, artSize);

                if (_art != null)
                {
                    using (var path = Round(rArt, 6))
                    {
                        var old = g.Clip;
                        g.SetClip(path);
                        g.DrawImage(_art, rArt);
                        g.Clip = old;
                    }
                }

                int waveW = ShowVisualizer ? Math.Max(40, Math.Min(200, WaveWidth)) : 0;
                int ctrlW = ShowControls ? 86 : 0;
                int right = Width - pad;
                int waveX = right - waveW;
                int ctrlX = waveX - (ctrlW > 0 ? ctrlW + 4 : 0);

                if (ShowVisualizer) DrawWave(g, new Rectangle(waveX, 6, waveW, Math.Max(10, Height - 12)));
                if (ShowControls) DrawControls(g, ctrlX);

                int textX = rArt.Right + 8;
                int textW = Math.Max(40, ctrlX - textX - 6);
                DrawTitle(g, new Rectangle(textX, 0, textW, Height));

                PushLayered(_canvas);
            }
            catch { }
        }

        private void DrawTitle(Graphics g, Rectangle box)
        {
            string title = TitleOverride ?? _np.Title ?? "";
            if (string.IsNullOrEmpty(title)) title = "♪ 等待播放…";

            using (var f = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular))
            using (var br = new SolidBrush(TextFg))
            using (var shadow = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            using (var sf = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
            {
                string shown = Ellipsis(g, title, f, box.Width);
                var sz = g.MeasureString(shown, f, int.MaxValue, StringFormat.GenericTypographic);
                int ty = (box.Height - (int)sz.Height) / 2;
                // 1px 暗影：背景全透明时，白字压在亮壁纸上才不会读不清
                g.DrawString(shown, f, shadow, box.X + 1, ty + 1, StringFormat.GenericTypographic);
                g.DrawString(shown, f, br, box.X, ty, StringFormat.GenericTypographic);
            }
        }

        /// <summary>截断成"前缀…"，保证不超宽（用户要求标题别写全长）。</summary>
        private static string Ellipsis(Graphics g, string s, Font f, int maxW)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sz = g.MeasureString(s, f, int.MaxValue, StringFormat.GenericTypographic);
            if (sz.Width <= maxW) return s;
            int lo = 0, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                var t = s.Substring(0, mid) + "…";
                if (g.MeasureString(t, f, int.MaxValue, StringFormat.GenericTypographic).Width <= maxW) lo = mid;
                else hi = mid - 1;
            }
            return lo <= 0 ? "…" : s.Substring(0, lo) + "…";
        }

        private void DrawWave(Graphics g, Rectangle box)
        {
            _viz.Snapshot(_levels);
            int n = AudioVisualizer.Bars;
            float slot = (float)box.Width / n;
            float bw = Math.Max(2f, slot * 0.55f);
            using (var br = new SolidBrush(Accent))
            {
                for (int i = 0; i < n; i++)
                {
                    float lv = _levels[i];
                    if (lv < 0.02f) lv = 0.02f + 0.02f * (float)Math.Abs(Math.Sin(i * 0.6 + _vizFrames * 0.02));
                    if (lv > 1f) lv = 1f;
                    int bh = Math.Max(2, (int)(lv * box.Height));
                    float x = box.X + i * slot + (slot - bw) / 2f;
                    using (var p = Round(new RectangleF(x, box.Bottom - bh, bw, bh), Math.Min(1.6f, bw / 2f)))
                        g.FillPath(br, p);
                }
            }
            _vizFrames++;
        }

        private void DrawControls(Graphics g, int x)
        {
            int s = Math.Min(20, Height - 12);
            int cy = Height / 2;
            _rPrev = new Rectangle(x, cy - s / 2, s, s);
            _rPlay = new Rectangle(_rPrev.Right + 4, cy - s / 2, s, s);
            _rNext = new Rectangle(_rPlay.Right + 4, cy - s / 2, s, s);

            using (var br = new SolidBrush(TextFg))
            {
                DrawGlyph(g, "⏮", _rPrev, br);
                if (_hoverPlay)
                {
                    using (var p = Round(_rPlay, s / 2))
                    using (var hb = new SolidBrush(Color.FromArgb(70, Accent)))
                        g.FillPath(hb, p);
                }
                DrawGlyph(g, _np.Status == "Playing" ? "⏸" : "▶", _rPlay, br);
                DrawGlyph(g, "⏭", _rNext, br);
            }
        }

        private void DrawGlyph(Graphics g, string glyph, Rectangle r, Brush br)
        {
            using (var f = new Font("Segoe UI Symbol", Math.Max(8f, r.Height * 0.58f), FontStyle.Regular))
            using (var shadow = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                var rs = new Rectangle(r.X + 1, r.Y + 1, r.Width, r.Height);
                g.DrawString(glyph, f, shadow, rs, sf);
                g.DrawString(glyph, f, br, r, sf);
            }
        }

        private static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = Math.Max(2, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseAllFigures();
            return p;
        }

        private static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Max(1f, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseAllFigures();
            return p;
        }

        private void PushLayered(Bitmap bmp)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(screen);
            IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(mem, hbmp);
            try
            {
                var dst = new POINT { X = Left, Y = Top };
                var size = new SIZE { W = bmp.Width, H = bmp.Height };
                var src = new POINT { X = 0, Y = 0 };
                byte alpha = (byte)Math.Max(10, Math.Min(255, (int)(OpacityPercent * 255 / 100)));
                var bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = AC_SRC_ALPHA };
                UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref bf, ULW_ALPHA);
            }
            finally
            {
                SelectObject(mem, old);
                DeleteObject(hbmp);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        // ---------- 交互 ----------
        private bool _dragging;
        private Point _dragStart, _winStart;

        private void OnDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (ShowControls && _rPlay.Contains(e.Location)) { _ = MediaProbe.TryTogglePlayPauseAsync(); return; }
            if (ShowControls && _rPrev.Contains(e.Location)) { _ = MediaProbe.TryPrevAsync(); return; }
            if (ShowControls && _rNext.Contains(e.Location)) { _ = MediaProbe.TryNextAsync(); return; }
            _dragging = true; _dragStart = Cursor.Position; _winStart = Location;
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                var p = Cursor.Position;
                Location = new Point(_winStart.X + (p.X - _dragStart.X), _winStart.Y + (p.Y - _dragStart.Y));
                Render();
                return;
            }
            bool hp = ShowControls && _rPlay.Contains(e.Location);
            bool hpr = ShowControls && _rPrev.Contains(e.Location);
            bool hn = ShowControls && _rNext.Contains(e.Location);
            if (hp != _hoverPlay || hpr != _hoverPrev || hn != _hoverNext)
            {
                _hoverPlay = hp; _hoverPrev = hpr; _hoverNext = hn;
                Cursor = (hp || hpr || hn) ? Cursors.Hand : Cursors.Default;
                Render();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            HandleWheel(e.Delta);
        }

        public bool HandleWheel(int delta)
        {
            try
            {
                int cur = AudioEndpoints.GetMasterVolume();
                if (cur < 0) cur = 50;
                int next = Math.Max(0, Math.Min(100, cur + (delta > 0 ? 2 : -2)));
                if (next != cur) AudioEndpoints.SetMasterVolume(next);
                TitleOverride = "音量 " + next + "%";
                Render();
                var t = new Timer { Interval = 1100 };
                t.Tick += (s, e) => { t.Stop(); t.Dispose(); TitleOverride = null; Render(); };
                t.Start();
                return true;
            }
            catch { return false; }
        }

        public bool CursorInside()
        {
            if (!Visible) return false;
            var p = Cursor.Position;
            return p.X >= Left && p.X <= Right && p.Y >= Top && p.Y <= Bottom;
        }

        // ---------- 轮询 ----------
        public void StartPolling()
        {
            _pollTimer.Start();
            _topTimer?.Start();
            _vizTimer.Start();
            _viz.Start();
            DockToTaskbar();
            Render();
            _ = RefreshAsync();
        }

        public void StopPolling()
        {
            _pollTimer.Stop();
            _topTimer?.Stop();
            _vizTimer.Stop();
            _viz.Stop();
        }

        private async Task RefreshAsync()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                _np = await MediaProbe.GetNowPlayingAsync();
                if (HideWhenIdle)
                {
                    bool idle = string.IsNullOrEmpty(_np.Title);
                    if (idle && Visible) { _vizTimer.Stop(); Hide(); }
                    else if (!idle && !Visible) { _vizTimer.Start(); Show(); DockToTaskbar(); }
                }
                string key = _np.Title + "|" + _np.Album + "|" + _np.Status;
                if (key != _lastKey)
                {
                    _lastKey = key;
                    var img = await MediaProbe.GetAlbumArtAsync();
                    try { _art?.Dispose(); } catch { }
                    _art = img;
                    Render();
                    // 如果小组件页选了「内置·WPF」，把同一份媒体信息转给 WPF 控件
                    WpfWidgetHostForm.PushNowPlaying(_np, _art);
                }
            }
            catch { }
            finally { _busy = false; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            DockToTaskbar();
            Render();
        }
    }
}
