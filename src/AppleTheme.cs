using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// AudioMon3tr Apple Design System（macOS Sequoia System Settings 视觉与交互规范）。
    ///
    /// 遵循 apple-design 技能核心原则：
    ///   1. 材质与层级：Sidebar（结构半透明感深层）→ Canvas（画布）→ Surface（浮起卡片）三层清晰递进；
    ///   2. 零锯齿抗锯齿绘制：彻底抛弃旧版粗糙的 Control.Region 裁切，改用 GDI+ HighQuality 抗锯齿自绘；
    ///   3. 瞬时按压反馈：按钮在 MouseDown 当帧即刻响应（缩放 + 压暗），绝不等 MouseUp；
    ///   4. 排版光学层次：PageTitle / SectionTitle / Body / BodyStrong / Small / Caption 清晰有序；
    ///   5. 明暗与高对比自适应：浅色/深色/跟随系统三态无缝切换，所有自定义控件实时重绘。
    /// </summary>
    public static class AppleTheme
    {
        // ---------------- 明暗模式 ----------------

        public static string Mode { get; private set; } = "system";
        public static bool Dark { get; private set; }

        public static event EventHandler Changed;

        public static void SetMode(string mode)
        {
            mode = Normalize(mode);
            bool modeChanged = Mode != mode;
            Mode = mode;
            bool dark = mode == "dark" || (mode == "system" && SystemPrefersDark());
            if (dark == Dark && !modeChanged) return;
            Dark = dark;
            var h = Changed;
            if (h != null) h(null, EventArgs.Empty);
        }

        public static string Normalize(string mode)
        {
            if (string.IsNullOrEmpty(mode)) return "system";
            mode = mode.Trim().ToLowerInvariant();
            return (mode == "light" || mode == "dark" || mode == "system") ? mode : "system";
        }

        public static bool SystemPrefersDark()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("AppsUseLightTheme");
                        if (v is int) return (int)v == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        // ---------------- Apple 系统调色板（macOS Sequoia 浅/深） ----------------

        private static Color L(int r, int g, int b) { return Color.FromArgb(r, g, b); }
        private static Color A(int a, int r, int g, int b) { return Color.FromArgb(a, r, g, b); }

        public static Color Canvas { get { return Dark ? L(22, 22, 24) : L(245, 245, 247); } }
        public static Color Surface { get { return Dark ? L(36, 36, 39) : Color.White; } }
        public static Color SurfaceElevated { get { return Dark ? L(46, 46, 50) : Color.White; } }
        public static Color Sidebar { get { return Dark ? L(28, 28, 31) : L(236, 236, 241); } }
        public static Color HeaderBar { get { return Dark ? L(28, 28, 31) : L(249, 249, 251); } }

        public static Color Border { get { return Dark ? L(62, 62, 66) : L(222, 222, 228); } }
        public static Color BorderSoft { get { return Dark ? L(48, 48, 52) : L(235, 235, 240); } }
        public static Color SpecularTop { get { return Dark ? A(26, 255, 255, 255) : A(180, 255, 255, 255); } }

        public static Color Text { get { return Dark ? L(245, 245, 247) : L(29, 29, 31); } }
        public static Color TextSecondary { get { return Dark ? L(152, 152, 159) : L(110, 110, 115); } }
        public static Color TextTertiary { get { return Dark ? L(110, 110, 118) : L(152, 152, 157); } }

        public static Color Accent { get { return Dark ? L(10, 132, 255) : L(0, 122, 255); } }
        public static Color AccentHover { get { return Dark ? L(45, 152, 255) : L(0, 108, 230); } }
        public static Color AccentPressed { get { return Dark ? L(0, 108, 224) : L(0, 92, 200); } }
        public static Color AccentSoft { get { return Dark ? L(26, 54, 88) : L(230, 242, 255); } }

        public static Color Success { get { return Dark ? L(48, 209, 88) : L(40, 167, 69); } }
        public static Color SuccessSoft { get { return Dark ? L(24, 58, 34) : L(232, 248, 236); } }
        public static Color Danger { get { return Dark ? L(255, 69, 58) : L(215, 42, 34); } }
        public static Color DangerSoft { get { return Dark ? L(68, 28, 26) : L(253, 236, 235); } }
        public static Color Warning { get { return Dark ? L(255, 159, 10) : L(217, 119, 6); } }

        public static Color Fill { get { return Dark ? L(54, 54, 58) : L(239, 239, 244); } }
        public static Color FillHover { get { return Dark ? L(66, 66, 71) : L(229, 229, 236); } }
        public static Color FillPressed { get { return Dark ? L(78, 78, 84) : L(217, 217, 226); } }
        public static Color InputBg { get { return Dark ? L(44, 44, 48) : L(246, 246, 249); } }
        public static Color Hover { get { return Dark ? L(44, 44, 48) : L(230, 230, 236); } }
        public static Color Shadow { get { return Dark ? A(70, 0, 0, 0) : A(16, 0, 0, 0); } }

        // ---------------- 光学排版系统 ----------------

        public static readonly string Family = PickFamily();
        public static readonly Font Body = new Font(Family, 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font BodyStrong = new Font(Family, 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Small = new Font(Family, 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font SmallStrong = new Font(Family, 8.5f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Caption = new Font(Family, 8f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font Title = new Font(Family, 14f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font PageTitle = new Font(Family, 16.5f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font SectionTitle = new Font(Family, 10.2f, FontStyle.Bold, GraphicsUnit.Point);

        private static string PickFamily()
        {
            string[] prefer = { "Microsoft YaHei UI", "PingFang SC", "Segoe UI Variable Text", "Segoe UI" };
            try
            {
                foreach (string name in prefer)
                {
                    try { using (var f = new FontFamily(name)) { if (f != null) return name; } }
                    catch { }
                }
            }
            catch { }
            return "Segoe UI";
        }

        // ---------------- 按钮语义标记 ----------------

        public const string TagPrimary = "apple:primary";
        public const string TagDestructive = "apple:destructive";
        public const string TagSecondary = "apple:secondary";

        public static T MarkPrimary<T>(T btn) where T : Button
        {
            if (btn != null) { btn.Tag = TagPrimary; btn.Invalidate(); }
            return btn;
        }

        public static T MarkDestructive<T>(T btn) where T : Button
        {
            if (btn != null) { btn.Tag = TagDestructive; btn.Invalidate(); }
            return btn;
        }

        // ---------------- 抗锯齿绘制原语 ----------------

        public static GraphicsPath RoundPath(Rectangle r, int radius)
        {
            return RoundPath(new RectangleF(r.X, r.Y, r.Width, r.Height), radius);
        }

        public static GraphicsPath RoundPath(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) { path.AddRectangle(r); return path; }
            if (radius <= 0.5f) { path.AddRectangle(r); return path; }
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, Color color, Rectangle r, int radius)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (var p = RoundPath(r, radius))
            using (var b = new SolidBrush(color))
            {
                var oldS = g.SmoothingMode;
                var oldP = g.PixelOffsetMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.FillPath(b, p);
                g.SmoothingMode = oldS;
                g.PixelOffsetMode = oldP;
            }
        }

        public static void FillRound(Graphics g, Color color, RectangleF r, float radius)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (var p = RoundPath(r, radius))
            using (var b = new SolidBrush(color))
            {
                var oldS = g.SmoothingMode;
                var oldP = g.PixelOffsetMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.FillPath(b, p);
                g.SmoothingMode = oldS;
                g.PixelOffsetMode = oldP;
            }
        }

        public static void DrawRound(Graphics g, Color color, Rectangle r, int radius, float width = 1f)
        {
            if (r.Width <= 1 || r.Height <= 1) return;
            using (var p = RoundPath(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), radius))
            using (var pen = new Pen(color, width))
            {
                var oldS = g.SmoothingMode;
                var oldP = g.PixelOffsetMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawPath(pen, p);
                g.SmoothingMode = oldS;
                g.PixelOffsetMode = oldP;
            }
        }

        public static void DrawRound(Graphics g, Color color, RectangleF r, float radius, float width = 1f)
        {
            if (r.Width <= 1 || r.Height <= 1) return;
            using (var p = RoundPath(r, radius))
            using (var pen = new Pen(color, width))
            {
                var oldS = g.SmoothingMode;
                var oldP = g.PixelOffsetMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawPath(pen, p);
                g.SmoothingMode = oldS;
                g.PixelOffsetMode = oldP;
            }
        }

        public static void DrawSoftShadow(Graphics g, Rectangle r, int radius, int depth = 4)
        {
            var oldS = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int baseAlpha = Dark ? 22 : 7;
            for (int i = depth; i >= 1; i--)
            {
                int alpha = Math.Min(255, baseAlpha + (depth - i) * (Dark ? 4 : 2));
                var rr = new RectangleF(r.X - i * 0.4f, r.Y + i * 0.7f, r.Width + i * 0.8f, r.Height + i * 0.5f);
                using (var p = RoundPath(rr, radius + i * 0.5f))
                using (var b = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
                    g.FillPath(b, p);
            }
            g.SmoothingMode = oldS;
        }

        public static Region RoundRegion(Size size, int radius)
        {
            if (size.Width <= 0 || size.Height <= 0) return new Region();
            using (var path = RoundPath(new Rectangle(0, 0, size.Width, size.Height), radius))
                return new Region(path);
        }

        // ---------------- Win11 DWM 圆角 + 深色标题栏 + 描边 ----------------

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWCP_ROUND = 2;

        private static int ColorToColorRef(Color c)
        {
            return c.R | (c.G << 8) | (c.B << 16);
        }

        public static void EnhanceWindow(IntPtr handle)
        {
            try
            {
                int round = DWMWCP_ROUND;
                DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
                int darkTitle = Dark ? 1 : 0;
                DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkTitle, sizeof(int));
                int caption = ColorToColorRef(HeaderBar);
                DwmSetWindowAttribute(handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
                int border = ColorToColorRef(Border);
                DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));
            }
            catch { }
        }

        // ---------------- 应用与刷新主题 ----------------

        public static void Apply(Form form)
        {
            try
            {
                form.BackColor = Canvas;
                form.ForeColor = Text;
                form.Font = Body;
                form.HandleCreated -= FormHandleCreated;
                form.HandleCreated += FormHandleCreated;
                if (form.IsHandleCreated) EnhanceWindow(form.Handle);
                foreach (Control c in form.Controls) StyleControl(c);
            }
            catch { }
        }

        private static void FormHandleCreated(object sender, EventArgs e)
        {
            var f = sender as Form;
            if (f != null && f.IsHandleCreated) EnhanceWindow(f.Handle);
        }

        public static void Refresh(Form form)
        {
            try
            {
                form.BackColor = Canvas;
                form.ForeColor = Text;
                if (form.IsHandleCreated) EnhanceWindow(form.Handle);
                foreach (Control c in form.Controls) StyleControl(c);
                form.Invalidate(true);
            }
            catch { }
        }

        public static void StyleControl(Control c)
        {
            if (c == null) return;

            if (c is AppleShell || c is AppleSidebar || c is AppleSegmentedControl)
            {
                // 外壳与 Apple 原生自绘控件自行管理颜色
                if (c is AppleShell shell)
                {
                    foreach (TabPage tp in shell.TabPages) StyleControl(tp);
                }
                return;
            }
            else if (c is MenuStrip ms) StyleMenu(ms);
            else if (c is Button b) StyleButton(b);
            else if (c is TextBox tb) StyleTextBox(tb);
            else if (c is ComboBox cb) StyleCombo(cb);
            else if (c is NumericUpDown num)
            {
                num.Font = Body;
                num.BorderStyle = BorderStyle.FixedSingle;
                num.BackColor = InputBg;
                num.ForeColor = Text;
            }
            else if (c is DataGridView gv) StyleGrid(gv);
            else if (c is ListView lv) StyleListView(lv);
            else if (c is ListBox lb)
            {
                lb.Font = Body;
                lb.BorderStyle = BorderStyle.FixedSingle;
                lb.BackColor = Surface;
                lb.ForeColor = Text;
            }
            else if (c is AppleGroupBox agb)
            {
                agb.BackColor = Surface;
                agb.ForeColor = TextSecondary;
                agb.Invalidate();
            }
            else if (c is GroupBox gb)
            {
                gb.Font = BodyStrong;
                gb.ForeColor = Text;
                gb.BackColor = Surface;
                gb.Invalidate();
            }
            else if (c is CheckBox chk)
            {
                chk.Font = Body;
                chk.ForeColor = Text;
                chk.BackColor = Color.Transparent;
            }
            else if (c is RadioButton rb)
            {
                rb.Font = Body;
                rb.ForeColor = Text;
                rb.BackColor = Color.Transparent;
            }
            else if (c is Label lbl)
            {
                StyleLabel(lbl);
            }
            else if (c is TrackBar trk)
            {
                trk.BackColor = (c.Parent != null && c.Parent.BackColor != Color.Transparent) ? c.Parent.BackColor : Surface;
            }
            else if (c is TabPage tp)
            {
                tp.BackColor = Canvas;
                tp.ForeColor = Text;
            }
            else if (c is TableLayoutPanel || c is FlowLayoutPanel || c is Panel)
            {
                if (c.Tag as string != "apple:keepbg")
                    c.BackColor = (c.Parent is AppleGroupBox || c.Parent is GroupBox) ? Surface : Canvas;
            }

            foreach (Control child in c.Controls) StyleControl(child);
        }

        private static void StyleLabel(Label lbl)
        {
            if (lbl.Font == null || Math.Abs(lbl.Font.Size - 9f) < 0.05f)
                lbl.Font = Body;

            // 自动修正硬编码的浅色/暗灰文字，确保深色模式下完全清晰
            string tag = lbl.Tag as string;
            if (tag == "apple:secondary") { lbl.ForeColor = TextSecondary; return; }
            if (tag == "apple:success") { lbl.ForeColor = Success; return; }
            if (tag == "apple:danger") { lbl.ForeColor = Danger; return; }
            if (tag == "apple:accent") { lbl.ForeColor = Accent; return; }

            var fc = lbl.ForeColor;
            if (fc == Color.Gray || fc == Color.DimGray || fc == Color.FromArgb(90, 90, 90) ||
                fc == Color.FromArgb(120, 120, 120) || fc == Color.FromArgb(60, 60, 60))
            {
                lbl.Tag = "apple:secondary";
                lbl.ForeColor = TextSecondary;
            }
            else if (fc == Color.FromArgb(30, 90, 30) || fc == Color.DarkGreen)
            {
                lbl.Tag = "apple:success";
                lbl.ForeColor = Success;
            }
            else if (fc == Color.Firebrick || fc == Color.Red)
            {
                lbl.Tag = "apple:danger";
                lbl.ForeColor = Danger;
            }
            else if (fc == SystemColors.ControlText || fc == Color.Black || fc == Color.FromArgb(40, 40, 48))
            {
                lbl.ForeColor = Text;
            }
            else if (Dark && (fc.R + fc.G + fc.B) < 220)
            {
                // 防止深色模式下出现暗字贴暗底
                lbl.ForeColor = Text;
            }
        }

        private static void StyleMenu(MenuStrip menu)
        {
            menu.BackColor = HeaderBar;
            menu.ForeColor = Text;
            menu.Font = Body;
            menu.Padding = new Padding(8, 3, 0, 3);
            menu.GripStyle = ToolStripGripStyle.Hidden;
            menu.Renderer = new ToolStripProfessionalRenderer(new AppleMenuColors()) { RoundedEdges = false };
        }

        // ---------------- 抗锯齿自绘按钮（含瞬时按下缩放反馈） ----------------

        private sealed class ButtonVisualState
        {
            public bool Hover;
            public bool Pressed;
        }

        private static readonly Dictionary<Button, ButtonVisualState> _btnStates = new Dictionary<Button, ButtonVisualState>();

        private static ButtonVisualState GetBtnState(Button b)
        {
            ButtonVisualState st;
            if (!_btnStates.TryGetValue(b, out st))
            {
                st = new ButtonVisualState();
                _btnStates[b] = st;
                b.Disposed += (s, e) => _btnStates.Remove(b);
            }
            return st;
        }

        private static void StyleButton(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Color.Transparent;
            b.FlatAppearance.MouseDownBackColor = Color.Transparent;
            b.UseVisualStyleBackColor = false;
            b.Font = (b.Tag as string == TagPrimary) ? BodyStrong : Body;
            b.Cursor = Cursors.Hand;
            b.Region = null; // 清除旧版粗糙 Region，全部走抗锯齿自绘
            if (b.Height < 30) b.Height = 30;

            GetBtnState(b);

            b.Paint -= ButtonPaint;
            b.Paint += ButtonPaint;
            b.MouseEnter -= ButtonEnter;
            b.MouseEnter += ButtonEnter;
            b.MouseLeave -= ButtonLeave;
            b.MouseLeave += ButtonLeave;
            b.MouseDown -= ButtonDown;
            b.MouseDown += ButtonDown;
            b.MouseUp -= ButtonUp;
            b.MouseUp += ButtonUp;
            b.Invalidate();
        }

        private static void ButtonEnter(object s, EventArgs e)
        {
            var b = (Button)s; GetBtnState(b).Hover = true; b.Invalidate();
        }

        private static void ButtonLeave(object s, EventArgs e)
        {
            var b = (Button)s; var st = GetBtnState(b); st.Hover = false; st.Pressed = false; b.Invalidate();
        }

        private static void ButtonDown(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var b = (Button)s; GetBtnState(b).Pressed = true; b.Invalidate();
        }

        private static void ButtonUp(object s, MouseEventArgs e)
        {
            var b = (Button)s; GetBtnState(b).Pressed = false; b.Invalidate();
        }

        private static void ButtonPaint(object sender, PaintEventArgs e)
        {
            var b = (Button)sender;
            var g = e.Graphics;
            var st = GetBtnState(b);

            // 使用父容器背景清底，实现完美抗锯齿圆角无毛边
            Color parentBg = (b.Parent != null && b.Parent.BackColor != Color.Transparent) ? b.Parent.BackColor : Canvas;
            g.Clear(parentBg);

            // 检查是否被业务代码显式高亮为选中态（如调音页四链路按钮）
            bool customActive = b.BackColor == Color.FromArgb(0, 120, 215) || b.BackColor == Accent;
            string tag = b.Tag as string;
            bool isPrimary = tag == TagPrimary || customActive;
            bool isDestructive = tag == TagDestructive;

            Color bg, fg, border;
            if (!b.Enabled)
            {
                bg = Dark ? L(42, 42, 45) : L(238, 238, 242);
                fg = TextTertiary;
                border = Color.Transparent;
            }
            else if (isPrimary)
            {
                bg = st.Pressed ? AccentPressed : (st.Hover ? AccentHover : Accent);
                fg = Color.White;
                border = Color.Transparent;
            }
            else if (isDestructive)
            {
                bg = st.Pressed ? Danger : (st.Hover ? DangerSoft : Fill);
                fg = st.Pressed ? Color.White : Danger;
                border = st.Hover ? A(90, Danger.R, Danger.G, Danger.B) : BorderSoft;
            }
            else
            {
                bg = st.Pressed ? FillPressed : (st.Hover ? FillHover : Fill);
                fg = Text;
                border = Dark ? A(28, 255, 255, 255) : BorderSoft;
            }

            // 瞬时按压微缩反馈（apple-design §1: Respond on pointer-down, scale ~0.97）
            float inset = (st.Pressed && b.Enabled) ? 1.2f : 0.5f;
            var rect = new RectangleF(inset, inset, b.Width - inset * 2f - 0.5f, b.Height - inset * 2f - 0.5f);
            float radius = Math.Min(8f, rect.Height / 2f);

            FillRound(g, bg, rect, radius);
            if (border != Color.Transparent)
                DrawRound(g, border, rect, radius, 1f);

            // 顶边微高光，模拟苹果按钮材质受光
            if (b.Enabled && !st.Pressed)
            {
                using (var pen = new Pen(isPrimary ? A(45, 255, 255, 255) : SpecularTop, 1f))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawLine(pen, rect.X + radius, rect.Y + 0.7f, rect.Right - radius, rect.Y + 0.7f);
                }
            }

            var textRect = new Rectangle(
                (int)Math.Round(rect.X + 4),
                (int)Math.Round(rect.Y + (st.Pressed ? 1 : 0)),
                Math.Max(1, (int)Math.Round(rect.Width - 8)),
                Math.Max(1, (int)Math.Round(rect.Height)));

            Font f = isPrimary ? BodyStrong : (b.Font ?? Body);
            TextRenderer.DrawText(g, b.Text, f, textRect, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        // ---------------- 输入框 / 下拉框 ----------------

        private static void StyleTextBox(TextBox tb)
        {
            tb.Region = null;
            tb.Font = Body;
            if (tb.Multiline && tb.ReadOnly)
            {
                tb.BorderStyle = BorderStyle.None;
                tb.BackColor = Surface;
                tb.ForeColor = Text;
            }
            else
            {
                tb.BorderStyle = BorderStyle.FixedSingle;
                tb.BackColor = InputBg;
                tb.ForeColor = Text;
            }
        }

        private static void StyleCombo(ComboBox cb)
        {
            cb.FlatStyle = FlatStyle.Flat;
            cb.BackColor = InputBg;
            cb.ForeColor = Text;
            cb.Font = Body;
            if (cb.Height < 28) cb.Height = 28;
        }

        // ---------------- 现代化 DataGridView ----------------

        public static void StyleGrid(DataGridView gv)
        {
            gv.EnableHeadersVisualStyles = false;
            gv.BackgroundColor = Surface;
            gv.BorderStyle = BorderStyle.None;
            gv.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            gv.GridColor = BorderSoft;
            gv.RowHeadersVisible = false;
            gv.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            gv.ColumnHeadersHeight = 36;
            gv.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            gv.ColumnHeadersDefaultCellStyle.BackColor = Canvas;
            gv.ColumnHeadersDefaultCellStyle.ForeColor = TextSecondary;
            gv.ColumnHeadersDefaultCellStyle.Font = SmallStrong;
            gv.ColumnHeadersDefaultCellStyle.SelectionBackColor = Canvas;
            gv.ColumnHeadersDefaultCellStyle.Padding = new Padding(10, 0, 10, 0);
            gv.DefaultCellStyle.BackColor = Surface;
            gv.DefaultCellStyle.ForeColor = Text;
            gv.DefaultCellStyle.Font = Body;
            gv.DefaultCellStyle.SelectionBackColor = AccentSoft;
            gv.DefaultCellStyle.SelectionForeColor = Text;
            gv.DefaultCellStyle.Padding = new Padding(10, 0, 10, 0);
            gv.AlternatingRowsDefaultCellStyle.BackColor = Dark ? L(40, 40, 43) : L(250, 250, 252);
            gv.RowTemplate.Height = 36;
            gv.AllowUserToResizeRows = false;
            gv.Font = Body;
        }

        // ---------------- 现代化 OwnerDraw ListView（macOS 表格规范） ----------------

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int LVM_SETEXTENDEDLISTVIEWSTYLE = 0x1036;
        private const int LVS_EX_DOUBLEBUFFER = 0x00010000;

        private static readonly HashSet<ListView> _hookedListViews = new HashSet<ListView>();

        private static void EnableListViewDoubleBuffer(ListView lv)
        {
            if (lv == null || lv.IsDisposed || !lv.IsHandleCreated) return;
            try { SendMessage(lv.Handle, LVM_SETEXTENDEDLISTVIEWSTYLE, (IntPtr)LVS_EX_DOUBLEBUFFER, (IntPtr)LVS_EX_DOUBLEBUFFER); }
            catch { }
        }

        private static void StyleListView(ListView lv)
        {
            lv.Font = Body;
            lv.BackColor = Surface;
            lv.ForeColor = Text;
            lv.BorderStyle = BorderStyle.None;
            lv.GridLines = false; // Apple 表格不用生硬网格线，改用极淡横分隔线
            lv.FullRowSelect = true;
            lv.OwnerDraw = true;

            if (_hookedListViews.Add(lv))
            {
                lv.HandleCreated += (s, e) => EnableListViewDoubleBuffer((ListView)s);
                lv.DrawColumnHeader += LvDrawColumnHeader;
                lv.DrawItem += LvDrawItem;
                lv.DrawSubItem += LvDrawSubItem;
                lv.Disposed += (s, e) => _hookedListViews.Remove(lv);
            }
            EnableListViewDoubleBuffer(lv);
            lv.Invalidate();
        }

        private static void LvDrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Canvas))
                g.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(BorderSoft))
                g.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            var r = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 12), e.Bounds.Height);
            TextRenderer.DrawText(g, e.Header.Text, SmallStrong, r, TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private static void LvDrawItem(object sender, DrawListViewItemEventArgs e)
        {
            var lv = (ListView)sender;
            // Details 视图下完全交由 LvDrawSubItem 按列绘制，避免鼠标悬停/hot-track 只触发 DrawItem 时把整行擦空
            if (lv.View == View.Details) return;

            var g = e.Graphics;
            bool selected = e.Item.Selected;
            var bounds = e.Bounds;

            using (var bg = new SolidBrush(Surface))
                g.FillRectangle(bg, bounds);

            if (selected)
            {
                var pill = new Rectangle(bounds.X + 4, bounds.Y + 2, Math.Max(4, bounds.Width - 8), Math.Max(4, bounds.Height - 4));
                FillRound(g, AccentSoft, pill, 7);
            }
            else
            {
                using (var pen = new Pen(BorderSoft))
                    g.DrawLine(pen, bounds.Left + 8, bounds.Bottom - 1, bounds.Right - 8, bounds.Bottom - 1);
            }
        }

        private static void LvDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            var lv = (ListView)sender;
            var g = e.Graphics;
            bool selected = e.Item.Selected;
            var bounds = e.Bounds;
            string text = e.SubItem.Text ?? "";

            using (var bg = new SolidBrush(Surface))
                g.FillRectangle(bg, bounds);

            if (selected)
            {
                int leftInset = e.ColumnIndex == 0 ? 4 : 0;
                int rightInset = e.ColumnIndex == lv.Columns.Count - 1 ? 4 : 0;
                var selRect = new Rectangle(
                    bounds.X + leftInset,
                    bounds.Y + 2,
                    Math.Max(1, bounds.Width - leftInset - rightInset),
                    Math.Max(4, bounds.Height - 4));
                using (var sb = new SolidBrush(AccentSoft))
                    g.FillRectangle(sb, selRect);
            }
            else
            {
                int leftInset = e.ColumnIndex == 0 ? 8 : 0;
                int rightInset = e.ColumnIndex == lv.Columns.Count - 1 ? 8 : 0;
                using (var pen = new Pen(BorderSoft))
                    g.DrawLine(pen, bounds.Left + leftInset, bounds.Bottom - 1, bounds.Right - rightInset, bounds.Bottom - 1);
            }

            int leftPad = 10;

            // 若开启 CheckBoxes，在第 0 列自绘 Apple 圆角复选框
            if (lv.CheckBoxes && e.ColumnIndex == 0)
            {
                var cbRect = new Rectangle(bounds.X + 10, bounds.Y + (bounds.Height - 16) / 2, 16, 16);
                if (e.Item.Checked)
                {
                    FillRound(g, Accent, cbRect, 4);
                    using (var pen = new Pen(Color.White, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawLines(pen, new[]
                        {
                            new PointF(cbRect.X + 3.8f, cbRect.Y + 8.2f),
                            new PointF(cbRect.X + 6.8f, cbRect.Y + 11.2f),
                            new PointF(cbRect.X + 12.2f, cbRect.Y + 5.0f)
                        });
                    }
                }
                else
                {
                    FillRound(g, InputBg, cbRect, 4);
                    DrawRound(g, Border, cbRect, 4, 1.2f);
                }
                leftPad = 32;
            }

            // 语义胶囊识别：热键冲突/错误、已显示、隐藏、已启用
            bool isErr = e.Item.ForeColor == Color.Firebrick || e.Item.ForeColor == Danger;
            bool isDim = e.Item.ForeColor == Color.DimGray || e.Item.ForeColor == Color.Gray;

            // 状态列或热键列采用 Apple 胶囊标签呈现
            string colName = (e.Header != null ? e.Header.Text : "") ?? "";
            if (colName == "状态" && !string.IsNullOrEmpty(text) && text != "—")
            {
                Color pillBg, pillFg;
                if (isErr || text.Contains("冲突") || text.Contains("失败") || text.Contains("占用"))
                {
                    pillBg = DangerSoft; pillFg = Danger;
                }
                else if (text.Contains("隐藏") || text.Contains("停用") || text.Contains("未绑") || text.Contains("禁用"))
                {
                    pillBg = Fill; pillFg = TextSecondary;
                }
                else
                {
                    pillBg = SuccessSoft; pillFg = Success;
                }
                var sz = TextRenderer.MeasureText(text, Caption);
                int pw = Math.Min(bounds.Width - 12, sz.Width + 10);
                int ph = Math.Min(bounds.Height - 6, 20);
                var pr = new Rectangle(bounds.X + 8, bounds.Y + (bounds.Height - ph) / 2, Math.Max(20, pw), Math.Max(14, ph));
                FillRound(g, pillBg, pr, ph / 2);
                TextRenderer.DrawText(g, text, Caption, pr, pillFg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            }

            if (colName == "热键" && !string.IsNullOrEmpty(text) && text != "—")
            {
                var sz = TextRenderer.MeasureText(text, SmallStrong);
                int pw = Math.Min(bounds.Width - 12, sz.Width + 10);
                int ph = Math.Min(bounds.Height - 6, 21);
                var pr = new Rectangle(bounds.X + 8, bounds.Y + (bounds.Height - ph) / 2, Math.Max(24, pw), Math.Max(15, ph));
                FillRound(g, isErr ? DangerSoft : Fill, pr, 5);
                DrawRound(g, isErr ? A(80, Danger.R, Danger.G, Danger.B) : Border, pr, 5, 1f);
                TextRenderer.DrawText(g, text, SmallStrong, pr, isErr ? Danger : Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                return;
            }

            Color fg = isErr ? Danger : (isDim ? TextSecondary : Text);
            if (selected && !isErr) fg = Text;

            var textRect = new Rectangle(bounds.X + leftPad, bounds.Y, Math.Max(1, bounds.Width - leftPad - 6), bounds.Height);
            Font font = (e.ColumnIndex == 0 && !isDim) ? BodyStrong : Body;
            TextRenderer.DrawText(g, text, font, textRect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>
    /// 矢量 SF-Symbol 风格图标绘制器（零位图模糊，完美适配任意 DPI 与明暗模式）。
    /// </summary>
    internal static class AppleIcons
    {
        public static void DrawNavIcon(Graphics g, string pageName, Rectangle rect, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float cx = rect.X + rect.Width / 2f;
            float cy = rect.Y + rect.Height / 2f;
            float s = Math.Min(rect.Width, rect.Height) * 0.56f;

            using (var pen = new Pen(color, 1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(color))
            {
                string key = pageName ?? "";
                if (key.Contains("热键"))
                {
                    // ⌘ Command 风格快捷键符号
                    float d = s * 0.34f;
                    g.DrawRectangle(pen, cx - d, cy - d, d * 2, d * 2);
                    g.DrawEllipse(pen, cx - d * 2.1f, cy - d * 2.1f, d * 1.15f, d * 1.15f);
                    g.DrawEllipse(pen, cx + d * 0.95f, cy - d * 2.1f, d * 1.15f, d * 1.15f);
                    g.DrawEllipse(pen, cx - d * 2.1f, cy + d * 0.95f, d * 1.15f, d * 1.15f);
                    g.DrawEllipse(pen, cx + d * 0.95f, cy + d * 0.95f, d * 1.15f, d * 1.15f);
                }
                else if (key.Contains("FxSound"))
                {
                    // 声波波形
                    float[] hs = { 0.35f, 0.85f, 0.55f, 0.95f, 0.40f };
                    for (int i = 0; i < hs.Length; i++)
                    {
                        float x = cx + (i - 2) * (s * 0.30f);
                        float hh = s * hs[i] * 0.55f;
                        g.DrawLine(pen, x, cy - hh, x, cy + hh);
                    }
                }
                else if (key.Contains("调音"))
                {
                    // 三轨均衡器滑块
                    float[] ky = { -0.25f, 0.25f, -0.10f };
                    for (int i = 0; i < 3; i++)
                    {
                        float x = cx + (i - 1) * (s * 0.44f);
                        g.DrawLine(pen, x, cy - s * 0.55f, x, cy + s * 0.55f);
                        float y = cy + ky[i] * s;
                        g.FillEllipse(brush, x - 2.1f, y - 2.1f, 4.2f, 4.2f);
                    }
                }
                else if (key.Contains("花再"))
                {
                    // 像素音响条 + 时钟点阵
                    var r = new RectangleF(cx - s * 0.62f, cy - s * 0.38f, s * 1.24f, s * 0.76f);
                    using (var p = AppleTheme.RoundPath(r, 2.5f)) g.DrawPath(pen, p);
                    g.FillEllipse(brush, cx - s * 0.36f, cy - 1.5f, 3f, 3f);
                    g.FillEllipse(brush, cx - 1.5f, cy - 1.5f, 3f, 3f);
                    g.FillEllipse(brush, cx + s * 0.36f - 3f, cy - 1.5f, 3f, 3f);
                }
                else if (key.Contains("电源"))
                {
                    // 闪电性能模式
                    var pts = new[]
                    {
                        new PointF(cx + s * 0.08f, cy - s * 0.62f),
                        new PointF(cx - s * 0.38f, cy + s * 0.06f),
                        new PointF(cx + s * 0.02f, cy + s * 0.06f),
                        new PointF(cx - s * 0.08f, cy + s * 0.62f),
                        new PointF(cx + s * 0.38f, cy - s * 0.06f),
                        new PointF(cx - s * 0.02f, cy - s * 0.06f)
                    };
                    g.FillPolygon(brush, pts);
                }
                else if (key.Contains("游戏"))
                {
                    // 手柄轮廓
                    var r = new RectangleF(cx - s * 0.62f, cy - s * 0.36f, s * 1.24f, s * 0.72f);
                    using (var p = AppleTheme.RoundPath(r, 4f)) g.DrawPath(pen, p);
                    g.DrawLine(pen, cx - s * 0.36f, cy, cx - s * 0.14f, cy);
                    g.DrawLine(pen, cx - s * 0.25f, cy - s * 0.11f, cx - s * 0.25f, cy + s * 0.11f);
                    g.FillEllipse(brush, cx + s * 0.16f, cy - 2.3f, 2.5f, 2.5f);
                    g.FillEllipse(brush, cx + s * 0.34f, cy + 0.3f, 2.5f, 2.5f);
                }
                else if (key.Contains("DLC"))
                {
                    // 旋钮表盘
                    g.DrawEllipse(pen, cx - s * 0.54f, cy - s * 0.54f, s * 1.08f, s * 1.08f);
                    g.DrawLine(pen, cx, cy, cx + s * 0.32f, cy - s * 0.30f);
                }
                else if (key.Contains("小组件"))
                {
                    // 播放卡片
                    var pts = new[]
                    {
                        new PointF(cx - s * 0.32f, cy - s * 0.48f),
                        new PointF(cx + s * 0.48f, cy),
                        new PointF(cx - s * 0.32f, cy + s * 0.48f)
                    };
                    g.FillPolygon(brush, pts);
                }
                else if (key.Contains("托盘"))
                {
                    // 任务栏托盘图标
                    var r = new RectangleF(cx - s * 0.58f, cy - s * 0.46f, s * 1.16f, s * 0.92f);
                    using (var p = AppleTheme.RoundPath(r, 2.5f)) g.DrawPath(pen, p);
                    g.DrawLine(pen, r.Left + 1, r.Bottom - s * 0.30f, r.Right - 1, r.Bottom - s * 0.30f);
                    g.FillEllipse(brush, r.Right - 5.2f, r.Bottom - 4.4f, 2.4f, 2.4f);
                }
                else if (key.Contains("设置"))
                {
                    // 齿轮
                    g.DrawEllipse(pen, cx - s * 0.34f, cy - s * 0.34f, s * 0.68f, s * 0.68f);
                    for (int i = 0; i < 6; i++)
                    {
                        double a = i * Math.PI / 3.0;
                        float x1 = cx + (float)Math.Cos(a) * s * 0.40f;
                        float y1 = cy + (float)Math.Sin(a) * s * 0.40f;
                        float x2 = cx + (float)Math.Cos(a) * s * 0.60f;
                        float y2 = cy + (float)Math.Sin(a) * s * 0.60f;
                        g.DrawLine(pen, x1, y1, x2, y2);
                    }
                }
                else
                {
                    // 信息 i 图标
                    g.DrawEllipse(pen, cx - s * 0.54f, cy - s * 0.54f, s * 1.08f, s * 1.08f);
                    g.FillEllipse(brush, cx - 1.2f, cy - s * 0.30f, 2.4f, 2.4f);
                    g.DrawLine(pen, cx, cy - s * 0.04f, cx, cy + s * 0.30f);
                }
            }
        }
    }

    internal class AppleMenuColors : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin { get { return AppleTheme.HeaderBar; } }
        public override Color MenuStripGradientEnd { get { return AppleTheme.HeaderBar; } }
        public override Color ToolStripDropDownBackground { get { return AppleTheme.SurfaceElevated; } }
        public override Color ImageMarginGradientBegin { get { return AppleTheme.SurfaceElevated; } }
        public override Color ImageMarginGradientMiddle { get { return AppleTheme.SurfaceElevated; } }
        public override Color ImageMarginGradientEnd { get { return AppleTheme.SurfaceElevated; } }
        public override Color MenuItemSelected { get { return AppleTheme.AccentSoft; } }
        public override Color MenuItemSelectedGradientBegin { get { return AppleTheme.AccentSoft; } }
        public override Color MenuItemSelectedGradientEnd { get { return AppleTheme.AccentSoft; } }
        public override Color MenuItemPressedGradientBegin { get { return AppleTheme.Hover; } }
        public override Color MenuItemPressedGradientEnd { get { return AppleTheme.Hover; } }
        public override Color MenuBorder { get { return AppleTheme.Border; } }
        public override Color MenuItemBorder { get { return AppleTheme.AccentSoft; } }
        public override Color SeparatorDark { get { return AppleTheme.BorderSoft; } }
        public override Color SeparatorLight { get { return AppleTheme.BorderSoft; } }
        public override Color StatusStripGradientBegin { get { return AppleTheme.Canvas; } }
        public override Color StatusStripGradientEnd { get { return AppleTheme.Canvas; } }
    }
}
