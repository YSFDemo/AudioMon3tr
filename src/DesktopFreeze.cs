using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioMon3tr
{
    /// <summary>
    /// 「定格停止」：把当前桌面那一帧截下来做静态壁纸，然后让 Wallpaper Engine 停止。
    /// 这样显存释放了，画面又停在你按下的那一帧，不会突然退回 Windows 壁纸（跳变太大）。
    ///
    /// 多显示器要点：
    ///  * 截的是"虚拟桌面"整体（所有屏幕按实际布局拼在一起），不是只截主屏；
    ///  * 设壁纸前把 Windows 壁纸样式切成「跨屏 Span(22)」，否则 Windows 会按单屏填充/裁剪，
    ///    结果就是第二块屏变黑或者画面错位；
    ///  * 原来的样式和壁纸路径都记下来，"播放"时还原。
    /// </summary>
    public static class DesktopFreeze
    {
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

        // 实测（多显示器 + 混合 DPI）：把截图线程切到 UNAWARE 时，GetSystemMetrics 给出的
        // 虚拟桌面才是真实拼合尺寸（4160x1734）；切成 PerMonitorV2 反而得到 4160x2560，
        // 截出来右上角会有一块黑的。所以这里用 UNAWARE。
        private static readonly IntPtr DPI_UNAWARE = new IntPtr(-1);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint param, string text, uint winIni);

        private const uint SPI_SETDESKWALLPAPER = 0x0014;
        private const uint SPIF_UPDATEINIFILE = 0x01;
        private const uint SPIF_SENDCHANGE = 0x02;

        // 虚拟桌面（所有显示器合起来的矩形）
        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        public static string Folder
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioMon3tr");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        public static string FreezeFile { get { return Path.Combine(Folder, "freeze.png"); } }
        private static string SavedStateFile { get { return Path.Combine(Folder, "wallpaper_before.txt"); } }

        /// <summary>读当前 Windows 壁纸设置（路径 + 样式 + 平铺）。</summary>
        private static void ReadWallpaperState(out string path, out string style, out string tile)
        {
            path = ""; style = "10"; tile = "0";
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                {
                    if (k == null) return;
                    path = (k.GetValue("WallPaper") as string) ?? "";
                    object s = k.GetValue("WallpaperStyle"); if (s != null) style = s.ToString();
                    object t = k.GetValue("TileWallpaper"); if (t != null) tile = t.ToString();
                }
            }
            catch { }
        }

        public static string CurrentWallpaper()
        {
            string p, s, t;
            ReadWallpaperState(out p, out s, out t);
            return p;
        }

        /// <summary>设壁纸。multiScreen=true 时会先把样式切成跨屏(Span)，保证多显示器拼对上。</summary>
        public static bool SetWallpaper(string path, bool multiScreen)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                if (multiScreen)
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
                    {
                        if (k != null)
                        {
                            k.SetValue("WallpaperStyle", "22", RegistryValueKind.String); // 22 = Span（跨屏）
                            k.SetValue("TileWallpaper", "0", RegistryValueKind.String);
                        }
                    }
                }
                return SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
            }
            catch { return false; }
        }

        /// <summary>
        /// <summary>用 PrintWindow 抓桌面窗口内容（壁纸层，不含其它程序窗口）。抓不到或大面积黑返回 null。</summary>
        private static Bitmap TryPrintWindow(IntPtr hwnd, int w, int h)
        {
            if (hwnd == IntPtr.Zero) return null;
            Bitmap bmp = null;
            Graphics g = null;
            IntPtr hdc = IntPtr.Zero;
            try
            {
                bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                g = Graphics.FromImage(bmp);
                hdc = g.GetHdc();
                bool ok = PrintWindow(hwnd, hdc, 2);   // PW_RENDERFULLCONTENT
                g.ReleaseHdc(hdc); hdc = IntPtr.Zero;
                g.Dispose(); g = null;
                if (!ok) { bmp.Dispose(); return null; }
                if (BlackRatio(bmp) > 0.55) { bmp.Dispose(); return null; }
                return bmp;
            }
            catch
            {
                if (hdc != IntPtr.Zero && g != null) { try { g.ReleaseHdc(hdc); } catch { } }
                if (g != null) g.Dispose();
                if (bmp != null) bmp.Dispose();
                return null;
            }
        }

        /// <summary>抽样估算纯黑像素占比（判断 PrintWindow 是否抓空）。</summary>
        private static double BlackRatio(Bitmap bmp)
        {
            int stepX = Math.Max(1, bmp.Width / 60);
            int stepY = Math.Max(1, bmp.Height / 34);
            int total = 0, black = 0;
            for (int y = 0; y < bmp.Height; y += stepY)
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    Color c = bmp.GetPixel(x, y);
                    total++;
                    if (c.R < 8 && c.G < 8 && c.B < 8) black++;
                }
            return total == 0 ? 1.0 : (double)black / total;
        }

        /// 截取"整个虚拟桌面"并存成 PNG。返回 true 表示截到了。
        /// 用 CopyFromScreen 按虚拟桌面范围截 —— 所见即所得：
        /// 你按下热键那一刻屏幕上是啥，定格出来就是啥。
        /// </summary>
        public static bool Capture(string outPath)
        {
            IntPtr oldCtx = IntPtr.Zero;
            bool ctxChanged = false;
            try { oldCtx = SetThreadDpiAwarenessContext(DPI_UNAWARE); ctxChanged = oldCtx != IntPtr.Zero; }
            catch { }

            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int w = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int h = GetSystemMetrics(SM_CYVIRTUALSCREEN);
            if (w <= 0 || h <= 0) { w = 1920; h = 1080; vx = 0; vy = 0; }

            Bitmap bmp = null;
            try
            {
                // ① 先试着只抓"桌面壁纸层"（不含你开着的窗口）
                bmp = TryPrintWindow(GetDesktopWindow(), w, h);
                string how = "壁纸层";
                if (bmp == null)
                {
                    // ② 抓不到就退化为整屏截图：所见即所得
                    bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(vx, vy, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                    how = "整屏截图（含窗口）";
                }

                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                bmp.Save(outPath, ImageFormat.Png);
                Log.Write("墙纸定格截图: " + w + "x" + h + "  方式=" + how + "（虚拟桌面从 " + vx + "," + vy + " 起）");
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("墙纸定格截图失败: " + ex.Message);
                return false;
            }
            finally
            {
                if (bmp != null) bmp.Dispose();
                if (ctxChanged) { try { SetThreadDpiAwarenessContext(oldCtx); } catch { } }
            }
        }

        /// <summary>记住"定格前"的壁纸路径与样式，供播放时还原。</summary>
        public static void SaveWallpaperBefore()
        {
            try
            {
                if (File.Exists(SavedStateFile)) return;   // 已经存过就别覆盖
                string p, s, t;
                ReadWallpaperState(out p, out s, out t);
                File.WriteAllText(SavedStateFile, (p ?? "") + "\r\n" + s + "\r\n" + t, System.Text.Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>还原定格前的壁纸路径和样式。</summary>
        public static bool RestoreWallpaperBefore()
        {
            try
            {
                if (!File.Exists(SavedStateFile)) return false;
                string[] lines = File.ReadAllText(SavedStateFile, System.Text.Encoding.UTF8).Split(new[] { "\r\n" }, StringSplitOptions.None);
                File.Delete(SavedStateFile);
                string p = lines.Length > 0 ? lines[0].Trim() : "";
                string s = lines.Length > 1 ? lines[1].Trim() : "10";
                string t = lines.Length > 2 ? lines[2].Trim() : "0";

                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
                {
                    if (k != null)
                    {
                        if (!string.IsNullOrEmpty(s)) k.SetValue("WallpaperStyle", s, RegistryValueKind.String);
                        if (!string.IsNullOrEmpty(t)) k.SetValue("TileWallpaper", t, RegistryValueKind.String);
                    }
                }
                if (string.IsNullOrEmpty(p) || !File.Exists(p)) return false;
                return SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, p, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
            }
            catch { return false; }
        }
    }
}
