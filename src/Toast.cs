using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// macOS 风格浮层通知卡片（HUD Notification）：
    ///   · 跟随 AppleTheme 浅色 / 深色自适应；
    ///   · 由 AppleSpring 临界阻尼弹簧驱动滑入与淡出（可随时打断就地更新，不叠多张）；
    ///   · WS_EX_NOACTIVATE 不抢焦点，点击立刻关闭。
    /// </summary>
    public class Toast : Form
    {
        private static Toast _current;
        private readonly Timer _timer;
        private readonly AppleSpring _slideSpring = new AppleSpring(0f, 1.0f, 0.32f);
        private string _bodyText = "";
        private bool _isError;
        private bool _closing;
        private int _targetX;
        private int _targetY;

        private const int EdgeMargin = 16;
        private const int CardWidth = 368;
        private const int SlideOffset = 28;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        private Toast(string text, bool isError, int milliseconds)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Opacity = 0.0;

            _bodyText = text ?? "";
            _isError = isError;

            ResizeToContent();
            AppleTheme.EnhanceWindow(Handle);

            _slideSpring.OnUpdate = progress =>
            {
                if (IsDisposed) return;
                float p = Math.Max(0f, Math.Min(1f, progress));
                Opacity = Math.Max(0.0, Math.Min(0.97, p * 0.97));
                Location = new Point(_targetX + (int)Math.Round((1f - p) * SlideOffset), _targetY);
            };
            _slideSpring.OnSettled = () =>
            {
                if (_closing && !IsDisposed)
                {
                    try { Close(); } catch { }
                }
            };

            _timer = new Timer { Interval = Math.Max(400, milliseconds) };
            _timer.Tick += (s, e) => { _timer.Stop(); BeginDismiss(); };

            MouseDown += (s, e) => { _timer.Stop(); BeginDismiss(); };
        }

        private void BeginDismiss()
        {
            if (_closing || IsDisposed) return;
            _closing = true;
            if (AppleSpring.ReducedMotion)
            {
                try { Close(); } catch { }
                return;
            }
            _slideSpring.AnimateTo(0f);
        }

        private void ResizeToContent()
        {
            BackColor = AppleTheme.SurfaceElevated;
            var measured = TextRenderer.MeasureText(_bodyText, AppleTheme.Body,
                new Size(CardWidth - 68, 0), TextFormatFlags.WordBreak);
            int h = Math.Max(66, measured.Height + 42);
            ClientSize = new Size(CardWidth, h);

            var wa = Screen.PrimaryScreen.WorkingArea;
            _targetX = wa.Right - Width - EdgeMargin;
            _targetY = wa.Bottom - Height - EdgeMargin;
            if (_slideSpring.Value <= 0.01f)
                Location = new Point(_targetX + SlideOffset, _targetY);
            else
                Location = new Point(_targetX, _targetY);
            Invalidate();
        }

        private void SetContent(string text, bool isError, int milliseconds)
        {
            _closing = false;
            _bodyText = text ?? "";
            _isError = isError;
            ResizeToContent();
            _slideSpring.AnimateTo(1f);
            _timer.Stop();
            _timer.Interval = Math.Max(400, milliseconds);
            _timer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            AppleTheme.EnhanceWindow(Handle);
            _slideSpring.AnimateTo(1f);
            _timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(AppleTheme.SurfaceElevated);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // 外边框 + 顶边微高光
            AppleTheme.DrawRound(g, AppleTheme.Border, new Rectangle(0, 0, Width, Height), 10, 1f);

            // 左侧语义状态条
            Color badgeColor = _isError ? AppleTheme.Danger : AppleTheme.Accent;
            var stripe = new Rectangle(12, 16, 4, Height - 32);
            AppleTheme.FillRound(g, badgeColor, stripe, 2);

            // 图标圆角底
            var iconBox = new Rectangle(24, (Height - 28) / 2, 28, 28);
            AppleTheme.FillRound(g, _isError ? AppleTheme.DangerSoft : AppleTheme.AccentSoft, iconBox, 8);
            AppleIcons.DrawNavIcon(g, _isError ? "说明" : "FxSound", iconBox, badgeColor);

            // 标题 + 正文
            TextRenderer.DrawText(g, "AudioMon3tr", AppleTheme.Caption,
                new Rectangle(60, 11, Width - 74, 16), AppleTheme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            TextRenderer.DrawText(g, _bodyText, AppleTheme.BodyStrong,
                new Rectangle(60, 29, Width - 74, Height - 38),
                _isError ? AppleTheme.Danger : AppleTheme.Text,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        /// <summary>显示/更新提示：已经显示着就就地换文字并重开弹簧，不会叠成好几个。</summary>
        public static void Show(string text, bool enabled = true, int milliseconds = 1200, bool isError = false)
        {
            if (!enabled) return;
            try
            {
                if (_current != null && !_current.IsDisposed && _current.Visible)
                {
                    _current.SetContent(text, isError, milliseconds);
                    return;
                }
                if (_current != null && !_current.IsDisposed)
                {
                    _current._timer.Stop();
                    _current.Close();
                    _current.Dispose();
                }
                _current = new Toast(text, isError, milliseconds);
                _current.Show();
            }
            catch { }
        }
    }
}
