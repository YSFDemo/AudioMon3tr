using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// macOS Sequoia「系统设置」内嵌分组卡片（Inset Grouped Card）：
    ///   · 12px 抗锯齿圆角 + 轻柔和投影 + 1px 极淡描边 + 顶边受光高光；
    ///   · 深色/浅色模式自动切换，子控件坐标完全兼容。
    /// </summary>
    internal class AppleGroupBox : GroupBox
    {
        public AppleGroupBox()
        {
            SetStyle(ControlStyles.UserPaint
                   | ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw, true);
            BackColor = AppleTheme.Surface;
            ForeColor = AppleTheme.TextSecondary;
            Font = AppleTheme.SmallStrong;
            AppleTheme.Changed += (s, e) =>
            {
                if (!IsDisposed)
                {
                    BackColor = AppleTheme.Surface;
                    ForeColor = AppleTheme.TextSecondary;
                    Invalidate();
                }
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color parentBg = (Parent != null && Parent.BackColor != Color.Transparent) ? Parent.BackColor : AppleTheme.Canvas;
            g.Clear(parentBg);

            var card = new Rectangle(2, 2, Width - 5, Height - 5);
            if (card.Width <= 4 || card.Height <= 4) return;

            AppleTheme.DrawSoftShadow(g, card, 12, 3);
            AppleTheme.FillRound(g, AppleTheme.Surface, card, 12);
            AppleTheme.DrawRound(g, AppleTheme.BorderSoft, card, 12, 1f);

            // 顶边微高光模拟磨砂卡片受光
            using (var pen = new Pen(AppleTheme.SpecularTop, 1f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawLine(pen, card.X + 12, card.Y + 1, card.Right - 12, card.Y + 1);
            }

            if (!string.IsNullOrEmpty(Text))
            {
                TextRenderer.DrawText(g, Text, AppleTheme.SmallStrong,
                    new Rectangle(card.X + 14, card.Y + 7, card.Width - 28, 20),
                    AppleTheme.TextSecondary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }
    }
}
