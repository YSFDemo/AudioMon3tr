using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace AudioMon3tr
{
    /// <summary>程序图标（直接画出来，不依赖外部资源文件）。</summary>
    public static class AppIcon
    {
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static Icon _cached;

        public static Icon Create()
        {
            if (_cached != null) return _cached;
            try
            {
                using (var bmp = new Bitmap(64, 64))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.Clear(Color.Transparent);
                        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, 64, 64),
                                   Color.FromArgb(0, 132, 232), Color.FromArgb(0, 78, 168), 45f))
                            g.FillEllipse(bg, 1, 1, 62, 62);

                        // 喇叭
                        using (var white = new SolidBrush(Color.White))
                        {
                            var body = new Point[] { new Point(16, 26), new Point(24, 26), new Point(33, 17), new Point(33, 47), new Point(24, 38), new Point(16, 38) };
                            g.FillPolygon(white, body);
                        }
                        using (var pen = new Pen(Color.White, 3.2f))
                        {
                            pen.StartCap = LineCap.Round;
                            pen.EndCap = LineCap.Round;
                            g.DrawArc(pen, 30, 20, 22, 24, -55, 110);
                            g.DrawArc(pen, 28, 13, 34, 38, -50, 100);
                        }
                    }
                    IntPtr h = bmp.GetHicon();
                    try
                    {
                        using (var tmp = Icon.FromHandle(h))
                            _cached = (Icon)tmp.Clone();
                    }
                    finally { DestroyIcon(h); }
                }
            }
            catch
            {
                _cached = SystemIcons.Application;
            }
            return _cached;
        }
    }
}
