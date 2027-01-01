using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>新增/编辑一个热键项的对话框。</summary>
    public class EditItemDialog : Form
    {
        private readonly bool _isNew;
        private readonly List<AudioEndpoint> _outputs;
        private readonly List<AudioEndpoint> _inputs;
        private readonly List<FxPreset> _presets;

        private TableLayoutPanel _grid;
        private TextBox _txtName;
        private ComboBox _cboType;
        private Label _lblHint;
        private Label _lblTarget;
        private ComboBox _cboTarget;
        private TextBox _txtCmd;    // exec：要运行的命令
        private TextBox _txtDir;    // exec：工作目录
        private Label _lblMic;
        private ComboBox _cboMic;
        private Label _lblFxPower;
        private ComboBox _cboFxPower;
        private Label _lblFx;
        private ComboBox _cboFx;
        private Label _lblChain;
        private ComboBox _cboChain;
        private Label _lblKey;
        private TextBox _txtKey;
        private Button _btnRecord;
        private Button _btnOk, _btnCancel;

        private bool _recording;
        private bool _suppressTargetChange;

        public HotkeyItem Result { get; private set; }

        private const string NoMic = "(不切换)";
        private const string NoFx = "(不处理)";
        private const int RowH = 32;
        private const int HintRow = 2;
        private const int TargetRow = 3;
        private const int MicRow = 4;
        private const int FxPowerRow = 5;
        private const int FxRow = 6;
        private const int ChainRow = 7;
        private const int KeyRow = 8;
        private const int ButtonRow = 9;

        private readonly bool _builtin;
        private readonly List<string> _tuneNames;

        public EditItemDialog(HotkeyItem item, bool isNew, List<AudioEndpoint> outputs,
                              List<AudioEndpoint> inputs, List<FxPreset> presets)
            : this(item, isNew, outputs, inputs, presets, false, null) { }

        public EditItemDialog(HotkeyItem item, bool isNew, List<AudioEndpoint> outputs,
                              List<AudioEndpoint> inputs, List<FxPreset> presets,
                              bool builtin, List<string> tuneNames)
        {
            _builtin = builtin;
            _tuneNames = tuneNames ?? new List<string>();
            _isNew = isNew;
            _outputs = outputs ?? new List<AudioEndpoint>();
            _inputs = inputs ?? new List<AudioEndpoint>();
            _presets = presets ?? new List<FxPreset>();

            Text = isNew ? "新增项目" : "编辑项目";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;

            _grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 10,
                Padding = new Padding(14, 12, 14, 10)
            };
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96f));
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100f));
            for (int i = 0; i < _grid.RowCount; i++)
                _grid.RowStyles.Add(new RowStyle(SizeType.Absolute, RowH));

            _txtName = new TextBox { Dock = DockStyle.Fill, Text = item.Label ?? "" };
            _cboType = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string k in Kind.All) _cboType.Items.Add(Kind.Display(k));
            _cboType.SelectedIndex = Math.Max(0, Array.IndexOf(Kind.All, Kind.Normalize(item.Type)));

            _lblHint = new Label { AutoSize = true, ForeColor = Color.Gray, MaximumSize = new Size(560, 0), Margin = new Padding(3, 2, 3, 6) };

            _lblTarget = new Label { AutoSize = true, Text = "目标设备", Anchor = AnchorStyles.Left };
            _cboTarget = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            _txtCmd = new TextBox { Dock = DockStyle.Fill, Visible = false };
            _txtDir = new TextBox { Dock = DockStyle.Fill, Visible = false };

            _lblMic = new Label { AutoSize = true, Text = "关联麦克风", Anchor = AnchorStyles.Left };
            _cboMic = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };

            _lblFxPower = new Label
            {
                AutoSize = true,
                Text = _builtin ? "调音方式" : "FxSound 电源",
                Anchor = AnchorStyles.Left
            };
            _cboFxPower = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            if (_builtin)
            {
                // 内置模式下不存在"开关 FxSound"这回事：EQ 由 Equalizer APO 常驻按设备套用
                _cboFxPower.Items.Add("内置调音（Equalizer APO 常驻）");
                _cboFxPower.SelectedIndex = 0;
                _cboFxPower.Enabled = false;
            }
            else
            {
                _cboFxPower.Items.Add("(不动)");
                _cboFxPower.Items.Add("开增益（套用预设）");
                _cboFxPower.Items.Add("关增益（旁路，不处理）");
                _cboFxPower.SelectedIndex = item.FxPower == "on" ? 1 : item.FxPower == "off" ? 2 : 0;
            }

            _lblFx = new Label
            {
                AutoSize = true,
                Text = _builtin ? "调音预设（Equalizer APO）" : "FxSound 预设",
                Anchor = AnchorStyles.Left
            };
            _cboFx = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };

            _lblChain = new Label { AutoSize = true, Text = "调音链路", Anchor = AnchorStyles.Left };
            _cboChain = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboChain.Items.Add("跟随全局（推荐）");
            _cboChain.Items.Add("外部 FxSound（FxSound.exe）");
            _cboChain.Items.Add("内置官方 DSP（VST，推荐）");
            _cboChain.Items.Add("Equalizer APO 原生 EQ");
            _cboChain.Items.Add("免费 VST 近似（ReaComp+限幅）");
            int ci = 0;
            switch ((item.TuneChain ?? "").ToLowerInvariant())
            {
                case "fxsound": ci = 1; break;
                case "official": ci = 2; break;
                case "native": ci = 3; break;
                case "freevst": ci = 4; break;
                default: ci = 0; break;
            }
            _cboChain.SelectedIndex = ci;

            _lblKey = new Label { AutoSize = true, Text = "全局热键", Anchor = AnchorStyles.Left };
            _txtKey = new TextBox { Dock = DockStyle.Fill, Text = item.Hotkey ?? "" };
            _btnRecord = new Button { Dock = DockStyle.Fill, Text = "录制", Margin = new Padding(6, 1, 0, 1) };

            _btnOk = new Button { Text = "确定", Size = new Size(96, 32), Margin = new Padding(4, 6, 4, 0) };
            _btnCancel = new Button { Text = "取消", Size = new Size(96, 32), DialogResult = DialogResult.Cancel, Margin = new Padding(4, 6, 0, 0) };

            AddRow(0, "名称", _txtName);
            AddRow(1, "类型", _cboType);
            _grid.Controls.Add(_lblHint, 0, HintRow);
            _grid.SetColumnSpan(_lblHint, 3);
            AddRow(TargetRow, _lblTarget, _cboTarget);
            _grid.Controls.Add(_txtCmd, 1, TargetRow);
            AddRow(MicRow, _lblMic, _cboMic);
            _grid.Controls.Add(_txtDir, 1, MicRow);
            AddRow(FxPowerRow, _lblFxPower, _cboFxPower);
            AddRow(FxRow, _lblFx, _cboFx);
            AddRow(ChainRow, _lblChain, _cboChain);

            _grid.Controls.Add(_lblKey, 0, KeyRow);
            _lblKey.Margin = new Padding(3, 6, 3, 0);
            _grid.Controls.Add(_txtKey, 1, KeyRow);
            _txtKey.Margin = new Padding(3, 4, 3, 4);
            _grid.Controls.Add(_btnRecord, 2, KeyRow);

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Margin = new Padding(0)
            };
            flow.Controls.Add(_btnCancel);
            flow.Controls.Add(_btnOk);
            _grid.Controls.Add(flow, 0, ButtonRow);
            _grid.SetColumnSpan(flow, 3);
            _grid.RowStyles[ButtonRow] = new RowStyle(SizeType.Absolute, 46f);

            Controls.Add(_grid);

            // 目标设备候选
            FillTargets(CurrentKind);
            _cboTarget.Text = item.Device ?? "";

            // 麦克风候选
            _cboMic.Items.Add(NoMic);
            foreach (var e in _inputs) _cboMic.Items.Add(e.Name);
            _cboMic.Text = string.IsNullOrEmpty(item.Mic) ? NoMic : item.Mic;
            _txtCmd.Text = item.Cmd ?? "";
            _txtDir.Text = item.WorkDir ?? "";

            // 预设候选：内置调音时列我们自己的预设（名字和 FxSound 同名，切换引擎不用改配置）
            _cboFx.Items.Add(NoFx);
            if (_builtin)
            {
                foreach (string n in _tuneNames) _cboFx.Items.Add(n);
                if (_cboFx.Items.Count == 1) foreach (var p in _presets) _cboFx.Items.Add(p.Name);
            }
            else
            {
                foreach (var p in _presets) _cboFx.Items.Add(p.Name);
            }
            _cboFx.Text = string.IsNullOrEmpty(item.FxPreset) ? NoFx : item.FxPreset;

            if (_isNew && _cboMic.Text == NoMic) SuggestMic();

            _cboType.SelectedIndexChanged += (s, e) => { FillTargets(CurrentKind); Relayout(); };
            _cboTarget.TextChanged += (s, e) => { if (_isNew && !_suppressTargetChange) SuggestMic(); };
            _btnRecord.Click += (s, e) => ToggleRecord();
            _txtKey.KeyDown += KeyBox_KeyDown;
            _btnOk.Click += (s, e) => Confirm();
            _btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            AcceptButton = _btnOk;
            CancelButton = _btnCancel;

            AppleTheme.MarkPrimary(_btnOk);
            Relayout();
            AppleTheme.Apply(this);
        }

        private void AddRow(int row, string label, Control ctl)
        {
            var lbl = new Label { AutoSize = true, Text = label, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 0) };
            AddRow(row, lbl, ctl);
        }

        private void AddRow(int row, Label lbl, Control ctl)
        {
            _grid.Controls.Add(lbl, 0, row);
            ctl.Margin = new Padding(3, 4, 3, 4);
            _grid.Controls.Add(ctl, 1, row);
            _grid.SetColumnSpan(ctl, 2);
        }

        private string CurrentKind { get { return Kind.All[Math.Max(0, _cboType.SelectedIndex)]; } }

        private void FillTargets(string kind)
        {
            _suppressTargetChange = true;
            string keep = _cboTarget.Text;
            _cboTarget.Items.Clear();
            if (kind == Kind.Audio)
                foreach (var e in _outputs) _cboTarget.Items.Add(e.Name);
            else if (kind == Kind.Mic)
                foreach (var e in _inputs) _cboTarget.Items.Add(e.Name);
            else if (kind == Kind.FxPreset)
                foreach (var p in _presets) _cboTarget.Items.Add(p.Name);
            _cboTarget.Text = keep;
            _suppressTargetChange = false;
        }

        private void SuggestMic()
        {
            string outName = _cboTarget.Text;
            if (string.IsNullOrEmpty(outName) || _inputs.Count == 0) return;
            string best = "";
            int bestScore = 0;
            foreach (var e in _inputs)
            {
                int sc = DeviceMatch.Score(outName, e.Name);
                if (sc > bestScore) { bestScore = sc; best = e.Name; }
            }
            if (bestScore >= 4 && best != "")
                _cboMic.Text = best;
        }

        private void ToggleRecord()
        {
            _recording = !_recording;
            _btnRecord.Text = _recording ? "按组合键…" : "录制";
            if (_recording) { _txtKey.Focus(); _txtKey.SelectAll(); }
        }

        private void KeyBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (!_recording) return;
            if (e.KeyCode == Keys.Escape)
            {
                // Esc = 取消录制
                _recording = false;
                _btnRecord.Text = "录制";
                e.SuppressKeyPress = true;
                e.Handled = true;
                return;
            }
            string s = HotkeyUtil.FromKeyEvent(e.KeyData);
            if (string.IsNullOrEmpty(s)) return;
            _txtKey.Text = s;
            _recording = false;
            _btnRecord.Text = "录制";
            e.SuppressKeyPress = true;
            e.Handled = true;
        }

        /// <summary>按类型显示/隐藏行，并把窗口高度收到刚好包住内容。</summary>
        private void Relayout()
        {
            string kind = CurrentKind;
            bool isAudio = kind == Kind.Audio;
            bool isExec = kind == Kind.Exec;
            bool needsTarget = isAudio || kind == Kind.Mic || kind == Kind.FxPreset;

            _lblTarget.Text = isExec ? "命令（程序/网址/命令行）"
                             : kind == Kind.FxPreset ? "预设名" : "目标设备";
            if (isExec) _lblMic.Text = "工作目录（可留空）";
            else _lblMic.Text = "关联麦克风";
            if (isAudio) _lblHint.Text = _builtin
                ? "内置调音模式：切到这台设备时 Equalizer APO 会自动套用「调音预设」里的 EQ，全程不碰 FxSound。"
                : "选系统当前的输出设备。切换时会顺带处理下面设置的麦克风和 FxSound。";
            else if (kind == Kind.Mic) _lblHint.Text = "选系统当前的录音设备（麦克风）。";
            else if (isExec) _lblHint.Text = "填程序路径、快捷方式、网址或整条命令（如 steam://run/730、shutdown -s -t 0）；热键按下后直接执行。";
            else if (kind == Kind.FxPreset) _lblHint.Text = "按热键把 FxSound 切到这个预设（需要 FxSound 1.2.10 以上）。";
            else if (kind == Kind.FxToggle) _lblHint.Text = "按热键开关 FxSound 的音频处理；没运行会自动帮它启动。";
            else if (kind == Kind.WallPause || kind == Kind.WallPlay) _lblHint.Text = "控制 Wallpaper Engine 的暂停/播放，不需要目标设备。";
            else if (kind == Kind.WallStop) _lblHint.Text = "停止 = 让 Wallpaper Engine 卸载壁纸，显存会释放；暂停只是冻住，显存仍然占着。";
            else _lblHint.Text = "";

            bool showHint = _lblHint.Text.Length > 0;
            _lblHint.Visible = showHint;
            SetRow(HintRow, showHint ? SizeType.AutoSize : SizeType.Absolute, showHint ? 0 : 0, showHint);
            SetRow(TargetRow, SizeType.Absolute, RowH, needsTarget);
            SetRow(MicRow, SizeType.Absolute, RowH, isAudio || isExec);
            SetRow(FxPowerRow, SizeType.Absolute, RowH, isAudio);
            SetRow(FxRow, SizeType.Absolute, RowH, isAudio);
            SetRow(ChainRow, SizeType.Absolute, RowH, isAudio);

            _lblTarget.Visible = _cboTarget.Visible = needsTarget;
            _txtCmd.Visible = isExec;
            _txtDir.Visible = isExec;
            _lblMic.Visible = isAudio || isExec;
            _cboMic.Visible = isAudio;
            _lblFxPower.Visible = _cboFxPower.Visible = isAudio;
            _lblFx.Visible = _cboFx.Visible = isAudio;
            _lblChain.Visible = _cboChain.Visible = isAudio;

            _grid.PerformLayout();
            int height = _grid.Padding.Top + _grid.Padding.Bottom;
            for (int i = 0; i < _grid.RowCount; i++)
            {
                float h;
                var style = _grid.RowStyles[i];
                if (style.SizeType == SizeType.Absolute) h = style.Height;
                else
                {
                    // AutoSize 行：用行内控件的实际高度
                    h = 0;
                    foreach (Control c in _grid.Controls)
                        if (_grid.GetRow(c) == i && c.Visible)
                            h = Math.Max(h, c.PreferredSize.Height + c.Margin.Vertical);
                }
                height += (int)h;
            }
            ClientSize = new Size(600, height + 6);
        }

        private void SetRow(int row, SizeType type, float height, bool visible)
        {
            _grid.RowStyles[row] = new RowStyle(type, height);
            foreach (Control c in _grid.Controls)
                if (_grid.GetRow(c) == row)
                    c.Visible = visible;
        }

        private void Confirm()
        {
            string label = _txtName.Text.Trim();
            if (label.Length == 0) { MessageBox.Show(this, "名称不能为空", "提示"); return; }
            string kind = CurrentKind;
            string target = _cboTarget.Text.Trim();
            string mic = _cboMic.Text.Trim();
            string fx = _cboFx.Text.Trim();
            if (mic == NoMic) mic = "";
            if (fx == NoFx) fx = "";

            if (kind == Kind.Exec && _txtCmd.Text.Trim().Length == 0)
            { MessageBox.Show(this, "请填写要运行的命令", "提示"); return; }
            if ((kind == Kind.Audio || kind == Kind.Mic) && target.Length == 0)
            { MessageBox.Show(this, "请选择或填写目标设备", "提示"); return; }
            if (kind == Kind.FxPreset && target.Length == 0)
            { MessageBox.Show(this, _builtin ? "请选择调音预设" : "请选择要切换到的 FxSound 预设", "提示"); return; }

            string key = _txtKey.Text.Trim();
            if (key.Length > 0)
            {
                var spec = HotkeyUtil.Parse(key);
                if (!spec.Ok) { MessageBox.Show(this, "热键写法有问题：" + spec.Error, "提示"); return; }
            }
            if (kind == Kind.Audio)
            {
                if (mic.Length > 0 && string.Equals(mic, target, StringComparison.OrdinalIgnoreCase))
                    mic = "";
            }
            else { mic = ""; fx = ""; }
            if (kind != Kind.Audio) fx = "";

            string[] chainValues = { "", "fxsound", "official", "native", "freevst" };
            string chainValue = (kind == Kind.Audio && _cboChain.SelectedIndex >= 0 && _cboChain.SelectedIndex < chainValues.Length)
                              ? chainValues[_cboChain.SelectedIndex] : "";

            string fxPower = "";
            if (kind == Kind.Audio)
                fxPower = _cboFxPower.SelectedIndex == 1 ? "on" : _cboFxPower.SelectedIndex == 2 ? "off" : "";

            Result = new HotkeyItem
            {
                Label = label,
                Type = kind,
                Hotkey = key,
                Device = (kind == Kind.Audio || kind == Kind.Mic || kind == Kind.FxPreset) ? target : "",
                Mic = mic,
                FxPreset = fx,
                FxPower = fxPower, TuneChain = chainValue,
                Cmd = kind == Kind.Exec ? _txtCmd.Text.Trim() : "",
                WorkDir = kind == Kind.Exec ? _txtDir.Text.Trim() : ""
            };
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>按设备名里的共同关键词猜测“哪个麦克风属于这个耳机/音箱”。</summary>
    public static class DeviceMatch
    {
        private static readonly string[] Noise =
        {
            "扬声器","麦克风","麦克风阵列","耳机","头戴式","显示器","数字输出","音频","realtek","nvidia",
            "high definition audio","audio","device","usb","(" ,")","（","）","[","]","-","_", "hda"
        };

        private static string Clean(string s)
        {
            string t = (s ?? "").ToLowerInvariant();
            foreach (string n in Noise) t = t.Replace(n, " ");
            return t.Trim();
        }

        public static int Score(string a, string b)
        {
            string x = Clean(a), y = Clean(b);
            if (x.Length == 0 || y.Length == 0) return 0;
            int best = 0;
            var prev = new int[y.Length + 1];
            var cur = new int[y.Length + 1];
            for (int i = 1; i <= x.Length; i++)
            {
                for (int j = 1; j <= y.Length; j++)
                {
                    if (x[i - 1] == y[j - 1])
                    {
                        cur[j] = prev[j - 1] + 1;
                        if (cur[j] > best) best = cur[j];
                    }
                    else cur[j] = 0;
                }
                var tmp = prev; prev = cur; cur = tmp;
                Array.Clear(cur, 0, cur.Length);
            }
            return best;
        }
    }
}
