using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>编辑一条"游戏跟随"配置。</summary>
    public class GameProfileDialog : Form
    {
        private TextBox _txtName, _txtExe;
        private ComboBox _cboPreset, _cboDevice, _cboMic, _cboPower, _cboOnly;
        private CheckBox _chkEnabled, _chkFocus;
        private Button _btnOk, _btnCancel;

        public GameProfile Result { get; private set; }

        private const string Keep = "(保持当前)";
        private const string NoFx = "(不处理)";
        private const string AnyDevice = "(任意设备都生效)";

        public GameProfileDialog(GameProfile g, List<AudioEndpoint> outputs,
                                 List<AudioEndpoint> inputs, List<FxPreset> presets)
        {
            Text = "游戏跟随配置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 10,
                Padding = new Padding(14, 12, 14, 10)
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96f));
            for (int i = 0; i < 9; i++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));

            int row = 0;
            _txtName = new TextBox { Dock = DockStyle.Fill, Text = g.Name ?? "" };
            AddRow(grid, ref row, "游戏名称", _txtName, 2);

            _txtExe = new TextBox { Dock = DockStyle.Fill, Text = g.Exe ?? "" };
            grid.Controls.Add(NewLabel("进程 / exe"), 0, row);
            _txtExe.Margin = new Padding(3, 5, 3, 4);
            grid.Controls.Add(_txtExe, 1, row);
            var btnBrowse = new Button { Text = "浏览…", Dock = DockStyle.Fill, Margin = new Padding(6, 4, 0, 4) };
            btnBrowse.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "游戏程序|*.exe|所有程序|*.exe" })
                    if (d.ShowDialog(this) == DialogResult.OK)
                    {
                        _txtExe.Text = d.FileName;
                        if (_txtName.Text.Trim().Length == 0)
                            _txtName.Text = System.IO.Path.GetFileNameWithoutExtension(d.FileName);
                    }
            };
            grid.Controls.Add(btnBrowse, 2, row);
            row++;

            var hint = new Label
            {
                AutoSize = true,
                ForeColor = Color.Gray,
                MaximumSize = new Size(560, 0),
                Margin = new Padding(3, 2, 3, 6),
                Text = "写 exe 的完整路径或只写进程名（例如 cs2.exe）都行；游戏启动时套用下面的配置，退出时恢复原样。\n「仅当当前设备」设了的话，只有当前输出设备是那一台时才生效（比如只在使用音响时套 CS 音效）。"
            };
            grid.Controls.Add(hint, 0, row);
            grid.SetColumnSpan(hint, 3);
            grid.RowStyles[row] = new RowStyle(SizeType.AutoSize);
            row++;

            _cboPreset = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            _cboPreset.Items.Add(NoFx);
            foreach (var p in presets) _cboPreset.Items.Add(p.Name);
            _cboPreset.Text = string.IsNullOrEmpty(g.FxPreset) ? NoFx : g.FxPreset;
            AddRow(grid, ref row, "FxSound 预设", _cboPreset, 2);

            _cboPower = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboPower.Items.Add("(自动)");          // 有预设就自动开
            _cboPower.Items.Add("打开 FxSound");
            _cboPower.Items.Add("关闭 FxSound");
            _cboPower.SelectedIndex = g.FxPower == "on" ? 1 : g.FxPower == "off" ? 2 : 0;
            AddRow(grid, ref row, "FxSound 电源", _cboPower, 2);

            _cboDevice = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            _cboDevice.Items.Add(Keep);
            foreach (var o in outputs) _cboDevice.Items.Add(o.Name);
            _cboDevice.Text = string.IsNullOrEmpty(g.Device) ? Keep : g.Device;
            AddRow(grid, ref row, "切到输出设备", _cboDevice, 2);

            _cboOnly = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            _cboOnly.Items.Add(AnyDevice);
            foreach (var o in outputs) _cboOnly.Items.Add(o.Name);
            _cboOnly.Text = string.IsNullOrEmpty(g.OnlyDevice) ? AnyDevice : g.OnlyDevice;
            AddRow(grid, ref row, "仅当当前设备", _cboOnly, 2);

            _cboMic = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
            _cboMic.Items.Add(Keep);
            foreach (var i2 in inputs) _cboMic.Items.Add(i2.Name);
            _cboMic.Text = string.IsNullOrEmpty(g.Mic) ? Keep : g.Mic;
            AddRow(grid, ref row, "切到麦克风", _cboMic, 2);

            _chkEnabled = new CheckBox { Text = "启用这条跟随", Checked = g.Enabled, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            grid.Controls.Add(_chkEnabled, 1, row);
            grid.SetColumnSpan(_chkEnabled, 2);
            row++;

            _chkFocus = new CheckBox
            {
                Text = "切出游戏窗口时也回退（alt-tab 出去就恢复原来的预设，切回来自动再套用）",
                Checked = g.FocusRevert,
                AutoSize = true,
                Margin = new Padding(3, 8, 3, 3)
            };
            grid.Controls.Add(_chkFocus, 1, row);
            grid.SetColumnSpan(_chkFocus, 2);
            row++;

            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = new Padding(0) };
            _btnCancel = new Button { Text = "取消", Size = new Size(92, 32), DialogResult = DialogResult.Cancel, Margin = new Padding(4, 8, 0, 0) };
            _btnOk = new Button { Text = "确定", Size = new Size(92, 32), Margin = new Padding(4, 8, 4, 0) };
            flow.Controls.Add(_btnCancel);
            flow.Controls.Add(_btnOk);
            grid.Controls.Add(flow, 0, row);
            grid.SetColumnSpan(flow, 3);
            grid.RowStyles[row] = new RowStyle(SizeType.Absolute, 48f);

            Controls.Add(grid);
            ClientSize = new Size(660, 436);

            _btnOk.Click += (s, e) => Confirm();
            _btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            AcceptButton = _btnOk;
            CancelButton = _btnCancel;

            AppleTheme.MarkPrimary(_btnOk);
            AppleTheme.Apply(this);
        }

        private static Label NewLabel(string text)
        {
            return new Label { AutoSize = true, Text = text, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 3, 0) };
        }

        private static void AddRow(TableLayoutPanel grid, ref int row, string label, Control ctl, int span)
        {
            grid.Controls.Add(NewLabel(label), 0, row);
            ctl.Margin = new Padding(3, 5, 3, 4);
            grid.Controls.Add(ctl, 1, row);
            grid.SetColumnSpan(ctl, span);
            row++;
        }

        private void Confirm()
        {
            string name = _txtName.Text.Trim();
            string exe = _txtExe.Text.Trim();
            if (exe.Length == 0) { MessageBox.Show(this, "请填写游戏程序（exe 路径或进程名）", "提示"); return; }
            if (name.Length == 0) name = System.IO.Path.GetFileNameWithoutExtension(exe);

            string preset = _cboPreset.Text.Trim();
            if (preset == NoFx) preset = "";
            string dev = _cboDevice.Text.Trim();
            if (dev == Keep) dev = "";
            string mic = _cboMic.Text.Trim();
            if (mic == Keep) mic = "";
            string only = _cboOnly.Text.Trim();
            if (only == AnyDevice) only = "";

            Result = new GameProfile
            {
                Name = name,
                Exe = exe,
                FxPreset = preset,
                Device = dev,
                Mic = mic,
                FxPower = _cboPower.SelectedIndex == 1 ? "on" : _cboPower.SelectedIndex == 2 ? "off" : "",
                Enabled = _chkEnabled.Checked,
                FocusRevert = _chkFocus.Checked,
                OnlyDevice = only
            };
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
