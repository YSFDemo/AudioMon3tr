using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioMon3tr
{
    public partial class MainForm : Form
    {
        private TabPage BuildFxTab()
        {
            var page = new TabPage("FxSound（外部）") { Padding = new Padding(3) };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(8, 8, 8, 4)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));

            _fxState = new Label { Dock = DockStyle.Fill, Text = "正在读取 FxSound 状态…" };
            layout.Controls.Add(_fxState, 0, 0);

            var lists = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
            lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));

            lists.Controls.Add(BuildListPane("FxSound 预设（双击 = 立即切换）", out _fxList, () => ApplySelectedPreset()), 0, 0);
            lists.Controls.Add(BuildListPane("FxSound 输出设备（双击 = 让 FxSound 切过去）", out _fxOutList, () => ApplySelectedFxOutput()), 1, 0);
            layout.Controls.Add(lists, 0, 1);

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 6, 0, 0)
            };
            var buttons = new (string Text, int W, Action Act)[]
            {
                ("刷新状态 / 列表", 132, () => RefreshFx(true)),
                ("立即切到此预设", 118, () => ApplySelectedPreset()),
                ("预设添加为热键项", 136, () => AddPresetAsItem()),
                ("添加“开关 FxSound”项", 158, () => AddToggleAsItem()),
                ("切到此输出设备", 122, () => ApplySelectedFxOutput()),
                ("打开 FxSound 界面", 134, () => OpenFxWindow()),
            };
            foreach (var b in buttons)
            {
                var btn = new Button { Text = b.Text, Size = new Size(b.W, 30), Margin = new Padding(3, 0, 3, 0) };
                var act = b.Act;
                btn.Click += (s, e) => act();
                flow.Controls.Add(btn);
            }
            layout.Controls.Add(flow, 0, 2);

            // 内置调音模式下这一页只是历史功能：给个明确提示，避免以为还在用 FxSound
            if (IsBuiltinTune())
            {
                var hint = new Label
                {
                    Dock = DockStyle.Bottom,
                    Height = 28,
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = Color.Firebrick,
                    Text = "当前是内置调音模式：FySound 不参与。调音走 " +
                           (_settings.FxDsp ? "FxSound 官方 DSP（VST）" : "Equalizer APO 原生 EQ") +
                           "，下面这些按钮只影响 FxSound 自己。"
                };
                page.Controls.Add(hint);
            }

            // ④ 锁灰：当前引擎不是「外部 FxSound」时，这一页只保留查看/提示，交互全部禁用
            if (IsBuiltinTune())
            {
                foreach (Control c in new Control[] { lists, flow }) c.Enabled = false;
                string engine = string.IsNullOrEmpty(_settings.TuneEngine) ? "内置调音" : _settings.TuneEngine;
                var lockBar = new Label
                {
                    Dock = DockStyle.Top,
                    Height = 30,
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = Color.Firebrick,
                    Text = "🔒 这一页已锁定：当前调音引擎是「" + engine + "」，不经过外部 FxSound。"
                         + "要用它，请到「调音」页把链路切到外部 FxSound。"
                };
                page.Controls.Add(lockBar);
            }

            page.Controls.Add(layout);
            return page;
        }

        private void RefreshFx(bool viaCli)
        {
            if (_fxState == null) return;
            _fxState.Text = "正在读取 FxSound 状态…";
            string exe = _settings.FxExe;
            Task.Run(() =>
            {
                FxStatus st;
                List<FxPreset> presets;
                try
                {
                    st = FxSound.GetStatus(exe, viaCli);
                    presets = st.Presets.Count > 0 ? st.Presets : FxSound.GetPresets(st.ExePath);
                }
                catch (Exception ex)
                {
                    Ui(() => { _fxState.Text = "读取 FxSound 失败: " + ex.Message; });
                    return;
                }
                Ui(() => UpdateFxUi(st, presets));
            });
        }

        private void UpdateFxUi(FxStatus st, List<FxPreset> presets)
        {
            _fxStatus = st;
            _presets = presets;
            string power = st.Power.HasValue ? (st.Power.Value ? "开启" : "关闭") : "未知";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("运行状态：" + (st.Running ? "正在运行" : "未运行") +
                          "      电源：" + power +
                          "      版本：" + (string.IsNullOrEmpty(st.Version) ? "未找到" : st.Version));
            sb.AppendLine("当前预设：" + (string.IsNullOrEmpty(st.CurrentPreset) ? "未知" : st.CurrentPreset) +
                          (string.IsNullOrEmpty(st.OutputDevice) ? "" : ("      FxSound 输出：" + st.OutputDevice)));
            sb.AppendLine("命令行：--power " + (st.SupportsPowerCli ? "√" : "×") +
                          "    --preset √    --output " + (st.SupportsOutputCli ? "√" : "×") +
                          "    --status " + (st.HasStatusJson ? "√" : "×") +
                          "         [FxSound 1.2.x 会接管系统默认设备，切输出请用下面的按钮或「FxSound 电源」字段]");
            sb.Append("程序路径：" + (string.IsNullOrEmpty(st.ExePath) ? "未找到（请在「设置」里指定）" : st.ExePath));
            if (!string.IsNullOrEmpty(st.Note)) sb.AppendLine().Append(st.Note);
            _fxState.Text = sb.ToString();

            string keep = _fxList.SelectedItem as string;
            _fxList.BeginUpdate();
            _fxList.Items.Clear();
            foreach (var p in presets)
            {
                string txt = p.Name + (p.Factory ? "    [内置]" : "    [我的]");
                int idx = _fxList.Items.Add(txt);
                if (!string.IsNullOrEmpty(st.CurrentPreset) &&
                    string.Equals(p.Name, st.CurrentPreset, StringComparison.OrdinalIgnoreCase))
                {
                    _fxList.Items[idx] = "✔ " + txt;
                    _fxList.SelectedIndex = idx;
                }
            }
            if (keep != null && _fxList.SelectedIndex < 0)
            {
                string want = keep.TrimStart('✔', ' ');
                for (int i = 0; i < _fxList.Items.Count; i++)
                {
                    string t = (_fxList.Items[i] as string ?? "").TrimStart('✔', ' ');
                    if (t.StartsWith(want, StringComparison.OrdinalIgnoreCase)) { _fxList.SelectedIndex = i; break; }
                }
            }
            _fxList.EndUpdate();

            // 输出设备列表
            string keepOut = _fxOutList.SelectedItem as string;
            _fxOutList.BeginUpdate();
            _fxOutList.Items.Clear();
            foreach (string d in st.OutputDevices)
            {
                // 跳过 FxSound 自己的虚拟设备：把它设成输出会形成回路，CPU 会飙高
                if (FxSound.IsOwnVirtualDevice(d)) continue;
                int idx = _fxOutList.Items.Add(d);
                if (string.Equals(d, st.OutputDevice, StringComparison.OrdinalIgnoreCase))
                {
                    _fxOutList.Items[idx] = "✔ " + d;
                    _fxOutList.SelectedIndex = idx;
                }
            }
            if (keepOut != null && _fxOutList.SelectedIndex < 0)
            {
                string want = keepOut.TrimStart('✔', ' ');
                for (int i = 0; i < _fxOutList.Items.Count; i++)
                {
                    string t = (_fxOutList.Items[i] as string ?? "").TrimStart('✔', ' ');
                    if (string.Equals(t, want, StringComparison.OrdinalIgnoreCase)) { _fxOutList.SelectedIndex = i; break; }
                }
            }
            _fxOutList.EndUpdate();
        }

        private void ApplySelectedFxOutput()
        {
            if (_fxOutList.SelectedItem == null) { Report("先在右边选中一个输出设备", true); return; }
            string dev = (_fxOutList.SelectedItem as string ?? "").TrimStart('✔', ' ');
            Report("FxSound 正在切输出 → " + dev + " …", false);
            string exe = _settings.FxExe;
            Task.Run(() =>
            {
                string err = FxSound.SetOutputDevice(exe, dev);
                Ui(() =>
                {
                    Report(err ?? ("FxSound 输出 → " + dev), err != null);
                    RefreshFx(true);
                });
            });
        }

        private string SelectedPresetName()
        {
            if (_fxList.SelectedItem == null) return "";
            string s = _fxList.SelectedItem as string ?? "";
            s = s.TrimStart('✔', ' ');
            int cut = s.IndexOf("    [", StringComparison.Ordinal);
            return cut > 0 ? s.Substring(0, cut) : s;
        }

        private void ApplySelectedPreset()
        {
            string name = SelectedPresetName();
            if (string.IsNullOrEmpty(name)) { Report("先在下面选中一个预设", true); return; }
            DoFxPreset(name);
        }

        private void AddPresetAsItem()
        {
            string name = SelectedPresetName();
            if (string.IsNullOrEmpty(name)) { Report("先在下面选中一个预设", true); return; }
            _items.Add(new HotkeyItem { Label = "FxSound:" + name, Type = Kind.FxPreset, Hotkey = "", Device = name });
            SaveAndApply(false);
            Report("已添加热键项「FxSound:" + name + "」，去「热键项」页给它设热键", false);
        }

        private void AddToggleAsItem()
        {
            if (_items.Exists(i => i.Type == Kind.FxToggle))
            {
                Report("已经有「FxSound 开关」这一项了", true);
                return;
            }
            _items.Add(new HotkeyItem { Label = "FxSound 开关", Type = Kind.FxToggle, Hotkey = "" });
            SaveAndApply(false);
            Report("已添加「FxSound 开关」，去「热键项」页给它设热键", false);
        }

        private void OpenFxWindow()
        {
            string exe = FxSound.LocateExe(_settings.FxExe);
            if (string.IsNullOrEmpty(exe)) { Report("找不到 FxSound.exe", true); return; }
            try
            {
                Process.Start(new ProcessStartInfo(exe)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? ""
                });
            }
            catch (Exception ex) { Report("启动失败: " + ex.Message, true); }
        }
    }
}
