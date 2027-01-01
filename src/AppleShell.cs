using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// macOS 风格分段控制器（Segmented Control），滑块由 AppleSpring 临界阻尼弹簧驱动，随时可打断。
    /// </summary>
    internal class AppleSegmentedControl : Control
    {
        private readonly string[] _labels;
        private int _selected;
        private int _hover = -1;
        private readonly AppleSpring _thumbSpring = new AppleSpring(0f, 1.0f, 0.25f);

        public event EventHandler SelectedIndexChanged;

        public AppleSegmentedControl(params string[] labels)
        {
            _labels = (labels != null && labels.Length > 0) ? labels : new[] { "自动", "浅色", "深色" };
            SetStyle(ControlStyles.UserPaint
                   | ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw, true);
            Height = 28;
            Cursor = Cursors.Hand;
            _thumbSpring.OnUpdate = _ => { if (!IsDisposed) Invalidate(); };
            AppleTheme.Changed += (s, e) => { if (!IsDisposed) Invalidate(); };
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                int v = Math.Max(0, Math.Min(_labels.Length - 1, value));
                if (v == _selected) return;
                _selected = v;
                _thumbSpring.AnimateTo(_selected);
                Invalidate();
                var h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public void SetSelectedSilent(int index)
        {
            int v = Math.Max(0, Math.Min(_labels.Length - 1, index));
            _selected = v;
            _thumbSpring.Snap(v);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || Width <= 0) return;
            int idx = (int)(e.X / ((float)Width / _labels.Length));
            SelectedIndex = idx;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Width <= 0) return;
            int idx = (int)(e.X / ((float)Width / _labels.Length));
            idx = Math.Max(0, Math.Min(_labels.Length - 1, idx));
            if (idx != _hover) { _hover = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != -1) { _hover = -1; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color parentBg = (Parent != null && Parent.BackColor != Color.Transparent) ? Parent.BackColor : AppleTheme.Sidebar;
            g.Clear(parentBg);

            var track = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color trackBg = AppleTheme.Dark ? Color.FromArgb(40, 40, 44) : Color.FromArgb(222, 222, 228);
            AppleTheme.FillRound(g, trackBg, track, 8f);

            float segW = (Width - 4f) / _labels.Length;
            float thumbX = 2f + _thumbSpring.Value * segW;
            var thumb = new RectangleF(thumbX, 2f, segW, Height - 4f);
            Color thumbBg = AppleTheme.Dark ? Color.FromArgb(68, 68, 74) : Color.White;
            AppleTheme.FillRound(g, thumbBg, thumb, 6.5f);
            AppleTheme.DrawRound(g, AppleTheme.Dark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0), thumb, 6.5f, 1f);

            for (int i = 0; i < _labels.Length; i++)
            {
                var r = new Rectangle((int)Math.Round(2f + i * segW), 0, (int)Math.Round(segW), Height);
                bool active = i == _selected;
                Color fg = active ? AppleTheme.Text : (i == _hover ? AppleTheme.Text : AppleTheme.TextSecondary);
                TextRenderer.DrawText(g, _labels[i], active ? AppleTheme.SmallStrong : AppleTheme.Small, r, fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>
    /// macOS Sequoia「系统设置」式左侧导航栏：
    ///   · 顶部品牌标识 + 快速搜索框（支持关键词直达）；
    ///   · 22×22 彩色圆角矢量 SF-Symbol 图标 + 弹簧滑行选中胶囊（AppleSpring 临界阻尼）；
    ///   · 按下当帧即刻反馈（apple-design §1）；
    ///   · 底部「自动 / 浅色 / 深色」分段切换器。
    /// </summary>
    internal class AppleSidebar : Control
    {
        private readonly List<Item> _items = new List<Item>();
        private readonly List<int> _visibleIndices = new List<int>();
        private int _selected = -1;
        private int _hover = -1;
        private int _pressed = -1;
        private string _filter = "";

        private readonly TextBox _searchBox;
        private readonly AppleSegmentedControl _themeSeg;
        private readonly AppleSpring _pillY = new AppleSpring(0f, 1.0f, 0.26f);
        private bool _pillInitialized;

        private const int RowHeight = 34;
        private const int RowGap = 3;
        private const int TopPad = 108;
        private const int SidePad = 12;
        private const int BottomReserve = 46;

        private class Item
        {
            public string Text;
            public Color Tint;
            public string Keywords;
        }

        private static readonly Color[] Tints =
        {
            Color.FromArgb(0, 122, 255),    // 热键项 - Apple Blue
            Color.FromArgb(88, 86, 214),    // FxSound - Indigo
            Color.FromArgb(52, 199, 89),    // 调音 - Green
            Color.FromArgb(255, 45, 85),    // 花再音响 - Pink/Red
            Color.FromArgb(255, 149, 0),    // 电源计划 - Orange
            Color.FromArgb(175, 82, 222),   // 游戏 - Purple
            Color.FromArgb(48, 176, 199),   // DLC - Teal
            Color.FromArgb(255, 59, 48),    // 小组件 - Coral Red
            Color.FromArgb(90, 200, 250),   // 托盘 - Cyan
            Color.FromArgb(142, 142, 147),  // 设置 - System Gray
            Color.FromArgb(50, 173, 230)    // 说明 - Sky Blue
        };

        public event EventHandler SelectedIndexChanged;
        public event Action<string> ThemeModeRequested;

        public AppleSidebar()
        {
            SetStyle(ControlStyles.UserPaint
                   | ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw
                   | ControlStyles.Selectable, true);
            TabStop = false;
            BackColor = AppleTheme.Sidebar;
            Font = AppleTheme.Body;

            // 快速搜索输入框（嵌在绘制的圆角搜索胶囊内）
            _searchBox = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = AppleTheme.Small,
                BackColor = AppleTheme.Dark ? Color.FromArgb(42, 42, 46) : Color.FromArgb(224, 224, 230),
                ForeColor = AppleTheme.Text,
                PlaceholderText = "搜索功能或设置…"
            };
            _searchBox.TextChanged += (s, e) =>
            {
                _filter = (_searchBox.Text ?? "").Trim();
                RebuildFilter();
            };
            _searchBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    _searchBox.Clear();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Enter && _visibleIndices.Count > 0)
                {
                    SelectedIndex = _visibleIndices[0];
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };
            Controls.Add(_searchBox);

            // 底部外观模式分段控制器
            _themeSeg = new AppleSegmentedControl("自动", "浅色", "深色");
            _themeSeg.SelectedIndexChanged += (s, e) =>
            {
                string mode = _themeSeg.SelectedIndex == 1 ? "light" : (_themeSeg.SelectedIndex == 2 ? "dark" : "system");
                var cb = ThemeModeRequested;
                if (cb != null) cb(mode);
            };
            Controls.Add(_themeSeg);

            _pillY.OnUpdate = _ => { if (!IsDisposed) Invalidate(); };
            AppleTheme.Changed += (s, e) =>
            {
                if (IsDisposed) return;
                BackColor = AppleTheme.Sidebar;
                SyncSearchColors();
                SyncThemeSegment();
                Invalidate();
            };
            SyncThemeSegment();
        }

        private void SyncSearchColors()
        {
            if (_searchBox == null) return;
            _searchBox.BackColor = AppleTheme.Dark ? Color.FromArgb(42, 42, 46) : Color.FromArgb(224, 224, 230);
            _searchBox.ForeColor = AppleTheme.Text;
        }

        public void SyncThemeSegment()
        {
            if (_themeSeg == null) return;
            string m = AppleTheme.Mode;
            int idx = m == "light" ? 1 : (m == "dark" ? 2 : 0);
            _themeSeg.SetSelectedSilent(idx);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (_searchBox != null)
                _searchBox.Bounds = new Rectangle(SidePad + 26, 70, Math.Max(40, Width - SidePad * 2 - 34), 20);
            if (_themeSeg != null)
                _themeSeg.Bounds = new Rectangle(SidePad, Math.Max(TopPad + 40, Height - 38), Math.Max(80, Width - SidePad * 2), 28);
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                int v = (value >= 0 && value < _items.Count) ? value : -1;
                if (v == _selected) return;
                _selected = v;
                AnimatePillToSelected();
                Invalidate();
                var h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        private void AnimatePillToSelected()
        {
            int visPos = _visibleIndices.IndexOf(_selected);
            if (visPos < 0) return;
            float targetY = RowY(visPos);
            if (!_pillInitialized)
            {
                _pillInitialized = true;
                _pillY.Snap(targetY);
            }
            else
            {
                _pillY.AnimateTo(targetY);
            }
        }

        public void SetItems(IEnumerable<TabPage> pages)
        {
            _items.Clear();
            int i = 0;
            foreach (TabPage p in pages)
            {
                string text = p.Text ?? "";
                _items.Add(new Item
                {
                    Text = text,
                    Tint = Tints[i % Tints.Length],
                    Keywords = KeywordsFor(text)
                });
                i++;
            }
            RebuildFilter();
        }

        private static string KeywordsFor(string title)
        {
            string t = title ?? "";
            if (t.Contains("热键")) return "快捷键 音频 输出 麦克风 壁纸 命令 exec hotkey audio mic";
            if (t.Contains("FxSound")) return "音效 预设 外部 fxsound preset";
            if (t.Contains("调音")) return "均衡器 eq eapo vst dsp demo7 obs 录屏 音量 链路";
            if (t.Contains("花再")) return "音响 像素屏 时钟 天气 hid pixelbar edifier";
            if (t.Contains("电源")) return "联想 拯救者 性能 野兽 均衡 安静 wmi power legion";
            if (t.Contains("游戏")) return "自动跟随 进程 扫描 game";
            if (t.Contains("DLC")) return "旋钮 音量 歌词 迷你面板 knob";
            if (t.Contains("小组件")) return "任务栏 媒体 切歌 封面 fluentflyout wpf widget";
            if (t.Contains("托盘")) return "任务栏 隐藏 图标 资源管理器 tray";
            if (t.Contains("设置")) return "自启 权限 路径 锁定 卸载 通知 toast settings";
            return "帮助 文档 版本 路径 help";
        }

        private void RebuildFilter()
        {
            _visibleIndices.Clear();
            string q = (_filter ?? "").ToLowerInvariant();
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.IsNullOrEmpty(q) ||
                    _items[i].Text.ToLowerInvariant().Contains(q) ||
                    _items[i].Keywords.ToLowerInvariant().Contains(q))
                {
                    _visibleIndices.Add(i);
                }
            }
            AnimatePillToSelected();
            Invalidate();
        }

        private int RowY(int visiblePos)
        {
            return TopPad + visiblePos * (RowHeight + RowGap);
        }

        private Rectangle RowRect(int visiblePos)
        {
            return new Rectangle(SidePad, RowY(visiblePos), Width - SidePad * 2, RowHeight);
        }

        private int HitTestVisible(Point p)
        {
            int maxY = Height - BottomReserve;
            if (p.Y >= maxY) return -1;
            for (int vi = 0; vi < _visibleIndices.Count; vi++)
                if (RowRect(vi).Contains(p)) return vi;
            return -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // 右边缘 1px 极淡分隔线
            using (var pen = new Pen(AppleTheme.BorderSoft))
                g.DrawLine(pen, Width - 1, 0, Width - 1, Height);

            // 顶部品牌头（macOS System Settings 左上角卡片风格）
            var brandIcon = new Rectangle(SidePad + 2, 16, 32, 32);
            AppleTheme.FillRound(g, AppleTheme.Accent, brandIcon, 8);
            AppleIcons.DrawNavIcon(g, "FxSound", brandIcon, Color.White);

            TextRenderer.DrawText(g, "AudioMon3tr", AppleTheme.Title,
                new Rectangle(SidePad + 42, 13, Width - SidePad * 2 - 42, 22), AppleTheme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            // 副标题
            TextRenderer.DrawText(g, "音频管家", AppleTheme.Caption,
                new Rectangle(SidePad + 43, 35, 100, 16), AppleTheme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            // 搜索胶囊背景
            var searchPill = new Rectangle(SidePad, 64, Width - SidePad * 2, 28);
            Color searchBg = AppleTheme.Dark ? Color.FromArgb(42, 42, 46) : Color.FromArgb(224, 224, 230);
            AppleTheme.FillRound(g, searchBg, searchPill, 8);
            // 放大镜矢量图标
            using (var spen = new Pen(AppleTheme.TextSecondary, 1.4f))
            {
                g.DrawEllipse(spen, searchPill.X + 9, searchPill.Y + 8, 9, 9);
                g.DrawLine(spen, searchPill.X + 16.5f, searchPill.Y + 15.5f, searchPill.X + 20f, searchPill.Y + 19f);
            }

            // 弹簧滑行选中胶囊（在所有项之下先绘，实现丝滑过渡）
            int selVis = _visibleIndices.IndexOf(_selected);
            if (selVis >= 0)
            {
                var pillRect = new RectangleF(SidePad, _pillY.Value, Width - SidePad * 2, RowHeight);
                if (pillRect.Bottom <= Height - BottomReserve + 4)
                    AppleTheme.FillRound(g, AppleTheme.Accent, pillRect, 8f);
            }

            // 导航项列表
            for (int vi = 0; vi < _visibleIndices.Count; vi++)
            {
                int idx = _visibleIndices[vi];
                var r = RowRect(vi);
                if (r.Bottom > Height - BottomReserve) break;

                bool sel = (idx == _selected);
                bool hover = (vi == _hover) && !sel;
                bool press = (vi == _pressed) && !sel;

                if (press)
                    AppleTheme.FillRound(g, AppleTheme.FillPressed, r, 8);
                else if (hover)
                    AppleTheme.FillRound(g, AppleTheme.Hover, r, 8);

                // 22×22 彩色圆角矢量图标
                var iconRect = new Rectangle(r.X + 8, r.Y + (RowHeight - 22) / 2, 22, 22);
                Color iconBg = sel ? Color.FromArgb(55, 255, 255, 255) : _items[idx].Tint;
                AppleTheme.FillRound(g, iconBg, iconRect, 6);
                AppleIcons.DrawNavIcon(g, _items[idx].Text, iconRect, Color.White);

                var textRect = new Rectangle(r.X + 38, r.Y, r.Width - 44, RowHeight);
                TextRenderer.DrawText(g, _items[idx].Text, sel ? AppleTheme.BodyStrong : AppleTheme.Body, textRect,
                    sel ? Color.White : AppleTheme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }

            if (_visibleIndices.Count == 0)
            {
                TextRenderer.DrawText(g, "没有匹配的功能页", AppleTheme.Small,
                    new Rectangle(SidePad, TopPad + 16, Width - SidePad * 2, 24), AppleTheme.TextSecondary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTestVisible(e.Location);
            if (h != _hover)
            {
                _hover = h;
                Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != -1 || _pressed != -1)
            {
                _hover = -1;
                _pressed = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int h = HitTestVisible(e.Location);
            if (h >= 0)
            {
                _pressed = h;
                SelectedIndex = _visibleIndices[h]; // 按下即切换（apple-design §1）
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed != -1) { _pressed = -1; Invalidate(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_visibleIndices.Count == 0) return;
            int curVis = _visibleIndices.IndexOf(_selected);
            int nextVis = curVis < 0 ? 0 : curVis - Math.Sign(e.Delta);
            nextVis = Math.Max(0, Math.Min(_visibleIndices.Count - 1, nextVis));
            SelectedIndex = _visibleIndices[nextVis];
        }
    }

    /// <summary>
    /// macOS Sequoia「系统设置」式主外壳：
    ///   · 左侧 236px 导航边栏（搜索 + 矢量图标 + 弹簧选中胶囊 + 外观分段开关）；
    ///   · 右侧 56px 顶部标题工具栏（大标题 + 副标题 + 保存/重载/更多菜单）+ 主内容区。
    /// 保持与 MainForm 的 TabPages / SelectedTab / SelectedIndex / SelectedIndexChanged 完全兼容。
    /// </summary>
    public class AppleShell : UserControl
    {
        private readonly AppleSidebar _sidebar = new AppleSidebar();
        private readonly Panel _right = new Panel();
        private readonly Panel _header = new Panel();
        private readonly Label _headerTitle = new Label();
        private readonly Label _headerSub = new Label();
        private readonly Button _btnSave = new Button();
        private readonly Button _btnReload = new Button();
        private readonly Button _btnMore = new Button();
        private readonly ContextMenuStrip _moreMenu = new ContextMenuStrip();
        private readonly Panel _body = new Panel();
        private readonly HiddenTabControl _inner = new HiddenTabControl();
        private int _index = -1;
        private bool _syncing;

        public sealed class PageCollection : IEnumerable<TabPage>
        {
            private readonly AppleShell _owner;
            internal PageCollection(AppleShell owner) { _owner = owner; }
            public int Count { get { return _owner._inner.TabPages.Count; } }
            public TabPage this[int i] { get { return _owner._inner.TabPages[i]; } }
            public void Add(TabPage page) { _owner.AddPage(page); }
            public IEnumerator<TabPage> GetEnumerator()
            {
                foreach (TabPage p in _owner._inner.TabPages) yield return p;
            }
            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public PageCollection TabPages { get; private set; }

        public event EventHandler SelectedIndexChanged;
        public event Action<string> ThemeModeRequested;

        public AppleShell()
        {
            TabPages = new PageCollection(this);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = AppleTheme.Canvas;

            _sidebar.Dock = DockStyle.Left;
            _sidebar.Width = 236;
            _sidebar.SelectedIndexChanged += (s, e) =>
            {
                if (_syncing) return;
                SelectedIndex = _sidebar.SelectedIndex;
            };
            _sidebar.ThemeModeRequested += mode =>
            {
                var cb = ThemeModeRequested;
                if (cb != null) cb(mode);
            };

            _right.Dock = DockStyle.Fill;
            _right.BackColor = AppleTheme.Canvas;

            // 顶部 macOS 导航栏
            _header.Dock = DockStyle.Top;
            _header.Height = 56;
            _header.BackColor = AppleTheme.HeaderBar;
            _header.Tag = "apple:keepbg";
            _header.Paint += (s, e) =>
            {
                using (var pen = new Pen(AppleTheme.BorderSoft))
                    e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
            };

            _headerTitle.Location = new Point(22, 8);
            _headerTitle.AutoSize = true;
            _headerTitle.Font = AppleTheme.PageTitle;
            _headerTitle.ForeColor = AppleTheme.Text;
            _headerTitle.BackColor = Color.Transparent;

            _headerSub.Location = new Point(23, 35);
            _headerSub.AutoSize = true;
            _headerSub.Font = AppleTheme.Caption;
            _headerSub.ForeColor = AppleTheme.TextSecondary;
            _headerSub.BackColor = Color.Transparent;

            _btnSave.Text = "保存并应用";
            _btnSave.Size = new Size(94, 30);
            _btnSave.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            AppleTheme.MarkPrimary(_btnSave);

            _btnReload.Text = "重新载入";
            _btnReload.Size = new Size(80, 30);
            _btnReload.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            _btnMore.Text = "⋯";
            _btnMore.Size = new Size(34, 30);
            _btnMore.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnMore.Click += (s, e) =>
            {
                _moreMenu.Renderer = new ToolStripProfessionalRenderer(new AppleMenuColors()) { RoundedEdges = false };
                _moreMenu.ForeColor = AppleTheme.Text;
                _moreMenu.Show(_btnMore, new Point(_btnMore.Width - _moreMenu.Width, _btnMore.Height + 4));
            };

            _header.Controls.Add(_headerTitle);
            _header.Controls.Add(_headerSub);
            _header.Controls.Add(_btnSave);
            _header.Controls.Add(_btnReload);
            _header.Controls.Add(_btnMore);
            _header.Resize += (s, e) => LayoutHeaderButtons();

            _body.Dock = DockStyle.Fill;
            _body.BackColor = AppleTheme.Canvas;
            _body.Padding = new Padding(12, 8, 12, 6);

            _inner.Dock = DockStyle.Fill;
            _inner.Appearance = TabAppearance.FlatButtons;
            _inner.ItemSize = new Size(1, 1);
            _inner.SizeMode = TabSizeMode.Fixed;
            _inner.Multiline = false;
            _inner.ShowToolTips = false;
            _inner.SelectedIndexChanged += (s, e) =>
            {
                if (_syncing) return;
                _index = _inner.SelectedIndex;
                _syncing = true;
                try { _sidebar.SelectedIndex = _index; }
                finally { _syncing = false; }
                UpdateHeaderText();
                var h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            };
            _body.Controls.Add(_inner);

            _right.Controls.Add(_body);
            _right.Controls.Add(_header);

            Controls.Add(_right);
            Controls.Add(_sidebar);

            AppleTheme.Changed += (s, e) =>
            {
                if (IsDisposed) return;
                BackColor = AppleTheme.Canvas;
                _right.BackColor = AppleTheme.Canvas;
                _body.BackColor = AppleTheme.Canvas;
                _header.BackColor = AppleTheme.HeaderBar;
                _headerTitle.ForeColor = AppleTheme.Text;
                _headerSub.ForeColor = AppleTheme.TextSecondary;
                AppleTheme.StyleControl(_btnSave);
                AppleTheme.StyleControl(_btnReload);
                AppleTheme.StyleControl(_btnMore);
                _sidebar.SyncThemeSegment();
                _header.Invalidate();
                _sidebar.Invalidate();
                Invalidate();
            };

            LayoutHeaderButtons();
        }

        private void LayoutHeaderButtons()
        {
            int rightX = Math.Max(260, _header.Width - 18);
            int y = 13;
            _btnMore.Location = new Point(rightX - _btnMore.Width, y);
            _btnReload.Location = new Point(_btnMore.Left - 8 - _btnReload.Width, y);
            _btnSave.Location = new Point(_btnReload.Left - 8 - _btnSave.Width, y);
        }

        /// <summary>绑定顶部工具栏动作与「⋯」更多菜单。</summary>
        public void ConfigureHeaderActions(
            Action onSave,
            Action onReload,
            Action onOpenFolder,
            Action onResetLayout,
            Action onDiagnostics,
            Action onHelp,
            Action onQuit)
        {
            _btnSave.Click += (s, e) => { if (onSave != null) onSave(); };
            _btnReload.Click += (s, e) => { if (onReload != null) onReload(); };

            _moreMenu.Items.Clear();
            _moreMenu.Items.Add("打开程序所在文件夹", null, (s, e) => { if (onOpenFolder != null) onOpenFolder(); });
            _moreMenu.Items.Add("重置窗口大小与布局", null, (s, e) => { if (onResetLayout != null) onResetLayout(); });
            _moreMenu.Items.Add(new ToolStripSeparator());
            _moreMenu.Items.Add("音频设备诊断", null, (s, e) => { if (onDiagnostics != null) onDiagnostics(); });
            _moreMenu.Items.Add("使用说明", null, (s, e) => { if (onHelp != null) onHelp(); });
            _moreMenu.Items.Add(new ToolStripSeparator());
            _moreMenu.Items.Add("退出 AudioMon3tr", null, (s, e) => { if (onQuit != null) onQuit(); });

            AppleTheme.StyleControl(_btnSave);
            AppleTheme.StyleControl(_btnReload);
            AppleTheme.StyleControl(_btnMore);
        }

        public void SyncThemeSegment()
        {
            _sidebar.SyncThemeSegment();
        }

        private void UpdateHeaderText()
        {
            string title = (_inner.SelectedTab != null ? _inner.SelectedTab.Text : "") ?? "";
            _headerTitle.Text = title;
            _headerSub.Text = SubtitleFor(title);
        }

        private static string SubtitleFor(string title)
        {
            if (string.IsNullOrEmpty(title)) return "";
            if (title.Contains("热键")) return "全局快捷键动作 · 音频输出 / 麦克风 / 壁纸 / 命令";
            if (title.Contains("FxSound")) return "管理外部 FxSound 预设与输出设备";
            if (title.Contains("调音")) return "四条互斥调音链路 · EQ 曲线 · 官方 DSP · OBS 集成";
            if (title.Contains("花再")) return "Halo PixelBar 原生 USB HID 校时与实时天气推送";
            if (title.Contains("电源")) return "联想拯救者 WMI 性能模式与循环热键";
            if (title.Contains("游戏")) return "按进程自动切换音频设备与调音预设";
            if (title.Contains("DLC")) return "旋钮音量接管 · 歌词条 · 迷你面板";
            if (title.Contains("小组件")) return "任务栏媒体控制器 · 内置自绘 / FluentFlyout / WPF";
            if (title.Contains("托盘")) return "管理 Windows 11 任务栏托盘图标常驻显示";
            if (title.Contains("设置")) return "开机自启权限 · 外部路径 · 音频输出锁定";
            return "快速手册与配置路径";
        }

        public void AddPage(TabPage page)
        {
            if (page == null) return;
            page.BackColor = AppleTheme.Canvas;
            page.Padding = new Padding(4);
            _inner.TabPages.Add(page);
            _sidebar.SetItems(_inner.TabPages.Cast<TabPage>());
            if (_index < 0)
            {
                SelectedIndex = 0;
                UpdateHeaderText();
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public TabPage SelectedTab
        {
            get { return _inner.SelectedTab; }
            set
            {
                int i = _inner.TabPages.IndexOf(value);
                if (i >= 0) SelectedIndex = i;
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int SelectedIndex
        {
            get { return _inner.SelectedIndex; }
            set
            {
                int v = (value >= 0 && value < _inner.TabPages.Count) ? value : -1;
                if (v < 0 || v == _inner.SelectedIndex) return;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _syncing = true;
                try { _inner.SelectedIndex = v; }
                finally { _syncing = false; }
                long tInner = sw.ElapsedMilliseconds;
                _index = v;
                _sidebar.SelectedIndex = v;
                _sidebar.Invalidate();
                UpdateHeaderText();
                long tHeader = sw.ElapsedMilliseconds;
                var h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
                long tTotal = sw.ElapsedMilliseconds;
                if (tTotal > 60)
                    Log.Write("切页耗时 [" + (SelectedTab != null ? SelectedTab.Text : "?") + "] 总" + tTotal + "ms（TabControl " + tInner + "ms / 侧栏+标题 " + (tHeader - tInner) + "ms / 事件 " + (tTotal - tHeader) + "ms）");
            }
        }
    }

    internal class HiddenTabControl : TabControl
    {
        private const int TCM_ADJUSTRECT = 0x1328;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == TCM_ADJUSTRECT)
            {
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }
    }
}
