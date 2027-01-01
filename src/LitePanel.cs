using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// FxSound 风格迷你面板（对应 FxSound 的 FxLiteView）：
    ///   左边「预设」列表，右边「输出设备」列表，深色 + 青绿主题。
    ///   · 点预设 → 立刻套到当前设备
    ///   · 点设备 → 切默认输出
    ///   · 鼠标在面板上滚轮 → 调音量
    /// 和任务栏歌词条互不影响，两个可以同时开。
    /// </summary>
    internal sealed class LitePanel : Form
    {
        // FxSound 那套配色
        private static readonly Color Bg = Color.FromArgb(32, 32, 36);
        private static readonly Color PanelBg = Color.FromArgb(26, 26, 30);
        private static readonly Color Accent = Color.FromArgb(0x22, 0xC1, 0xA0);
        private static readonly Color TextNormal = Color.FromArgb(230, 230, 235);
        private static readonly Color TextDim = Color.FromArgb(150, 150, 158);
        private static readonly Color SelBg = Color.FromArgb(0x1B, 0x3E, 0x38);

        private readonly Label _title;
        private readonly Label _chain;
        private readonly ListBox _presets;
        private readonly ListBox _devices;
        private readonly Label _foot;
        private bool _loading;

        public event Action<string> PresetChosen;   // 预设名
        public event Action<string> DeviceChosen;   // 设备名

        public LitePanel()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Bg;
            Size = new Size(520, 268);
            Padding = new Padding(1);   // 留一圈边框

            // 顶部：标题 + 当前链路
            _title = new Label
            {
                Text = "AudioMon3tr · 调音",
                ForeColor = Accent,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                Bounds = new Rectangle(14, 10, 260, 22),
                BackColor = Color.Transparent
            };
            _chain = new Label
            {
                Text = "",
                ForeColor = TextDim,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                TextAlign = ContentAlignment.MiddleRight,
                Bounds = new Rectangle(280, 10, 226, 22),
                BackColor = Color.Transparent
            };

            int top = 60, boxH = 148;
            var lblP = new Label
            {
                Text = "预设",
                ForeColor = TextDim,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                Bounds = new Rectangle(16, top - 20, 120, 16),
                BackColor = Color.Transparent
            };
            var lblD = new Label
            {
                Text = "输出设备",
                ForeColor = TextDim,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                Bounds = new Rectangle(274, top - 20, 120, 16),
                BackColor = Color.Transparent
            };

            _presets = MakeList(new Rectangle(14, top, 248, boxH));
            _devices = MakeList(new Rectangle(272, top, 234, boxH));

            _foot = new Label
            {
                Text = "点击切换 · 滚轮调音量 · 双击标题收起",
                ForeColor = TextDim,
                Font = new Font("Microsoft YaHei UI", 8f),
                Bounds = new Rectangle(16, top + boxH + 8, 486, 18),
                BackColor = Color.Transparent
            };

            Controls.AddRange(new Control[] { _title, _chain, lblP, lblD, _presets, _devices, _foot });

            _presets.SelectedIndexChanged += (s, e) =>
            {
                if (_loading || _presets.SelectedItem == null) return;
                string n = _presets.SelectedItem.ToString();
                if (n.StartsWith("✓ ")) n = n.Substring(2);
                PresetChosen?.Invoke(n);
            };
            _devices.SelectedIndexChanged += (s, e) =>
            {
                if (_loading || _devices.SelectedItem == null) return;
                string n = _devices.SelectedItem.ToString();
                if (n.StartsWith("● ")) n = n.Substring(2);
                DeviceChosen?.Invoke(n);
            };

            // 拖动：按住标题区或空白处
            MouseDown += DragStart;
            _title.MouseDown += DragStart;
            _chain.MouseDown += DragStart;
            MouseMove += DragMove;
            MouseUp += (s, e) => { _dragging = false; };
            _title.DoubleClick += (s, e) => Hide();
        }

        private ListBox MakeList(Rectangle r)
        {
            return new ListBox
            {
                Bounds = r,
                BackColor = PanelBg,
                ForeColor = TextNormal,
                BorderStyle = BorderStyle.None,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 24
            }.Also(lb => lb.DrawItem += DrawItem);
        }

        private void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var lb = (ListBox)sender;
            string text = Convert.ToString(lb.Items[e.Index]);
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using (var b = new SolidBrush(sel ? SelBg : PanelBg)) e.Graphics.FillRectangle(b, e.Bounds);
            bool isCurrent = text.StartsWith("✓ ") || text.StartsWith("● ");
            using (var b = new SolidBrush(isCurrent ? Accent : (sel ? Color.White : TextNormal)))
                e.Graphics.DrawString(text, lb.Font, b, e.Bounds.X + 8, e.Bounds.Y + 4);
        }

        private bool _dragging;
        private Point _dragStart, _winStart;

        private void DragStart(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragStart = Cursor.Position;
            _winStart = Location;
        }

        private void DragMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            var p = Cursor.Position;
            Location = new Point(_winStart.X + (p.X - _dragStart.X), _winStart.Y + (p.Y - _dragStart.Y));
        }

        /// <summary>填充内容：预设列表 + 设备列表（当前项前面加标记）。</summary>
        public void Fill(IEnumerable<string> presets, string currentPreset,
                         IEnumerable<string> devices, string currentDevice, string chainText)
        {
            _loading = true;
            try
            {
                _presets.Items.Clear();
                foreach (string p in presets)
                {
                    bool cur = string.Equals(p, currentPreset, StringComparison.OrdinalIgnoreCase);
                    _presets.Items.Add((cur ? "✓ " : "  ") + p);
                }
                _devices.Items.Clear();
                foreach (string d in devices)
                {
                    bool cur = string.Equals(d, currentDevice, StringComparison.OrdinalIgnoreCase);
                    _devices.Items.Add((cur ? "● " : "  ") + d);
                }
                _chain.Text = chainText ?? "";
            }
            finally { _loading = false; }
        }

        public void DockBottomLeft()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + 16, wa.Bottom - Height - 12);
        }

        public void EnsureVisibleOnScreen()
        {
            var wa = Screen.FromControl(this).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(Location.X, wa.Right - Width));
            int y = Math.Max(wa.Top, Math.Min(Location.Y, wa.Bottom - Height));
            Location = new Point(x, y);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Accent, 1f))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        /// <summary>滚轮调音量（面板能拿到焦点，所以直接用原生 MouseWheel）。</summary>
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            try
            {
                int cur = AudioEndpoints.GetMasterVolume();
                if (cur < 0) cur = 50;
                int next = Math.Max(0, Math.Min(100, cur + (e.Delta > 0 ? 2 : -2)));
                if (next != cur) AudioEndpoints.SetMasterVolume(next);
                _foot.Text = "音量 " + next + "%    · 点击切换 · 滚轮调音量 · 双击标题收起";
            }
            catch { }
        }
    }

    internal static class ControlExt
    {
        public static T Also<T>(this T c, Action<T> act) { act(c); return c; }
    }
}
