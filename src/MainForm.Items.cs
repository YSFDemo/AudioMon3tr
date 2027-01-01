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
        private Label _itemsPipe;
        private ColumnHeader _colPreset;

        /// <summary>把链路枚举翻译成人话（列表里显示）。</summary>
        private string ChainDisplay(HotkeyItem it)
        {
            string c = EffectiveChain(it);
            string tail = string.IsNullOrEmpty(it.TuneChain) ? "（跟随全局）" : "（单独指定）";
            switch (c)
            {
                case "official": return "内置官方 DSP" + tail;
                case "native": return "EAPO 原生 EQ" + tail;
                case "freevst": return "免费 VST 近似" + tail;
                case "fxsound": return "外部 FxSound" + tail;
                default: return "—";
            }
        }

        /// <summary>当前全局链路（会写进底部状态条）。</summary>
        private string GlobalChainName()
        {
            if (!IsBuiltinTune()) return "外部 FxSound（FxSound.exe）";
            if (_settings.FxDsp) return "内置官方 DSP（VST）";
            if (_settings.FreeVst) return "免费 VST 近似";
            return "Equalizer APO 原生 EQ";
        }

        private void RefreshItemsStatus()
        {
            if (_itemsPipe == null) return;
            int n = 0, diff = 0;
            foreach (var it in _items)
            {
                if (it.Type != Kind.Audio) continue;
                n++;
                if (!string.IsNullOrEmpty(it.TuneChain) && it.TuneChain != (IsBuiltinTune() ? (_settings.FxDsp ? "official" : (_settings.FreeVst ? "freevst" : "native")) : "fxsound"))
                    diff++;
            }
            string extra = diff > 0 ? "（其中 " + diff + " 条单独指定了别的链路）" : "";
            _itemsPipe.Text = "当前调音管线: " + GlobalChainName() + extra +
                              "     |     " + EqualizerApo.Describe();
            _itemsPipe.Tag = "apple:success";
            _itemsPipe.ForeColor = AppleTheme.Success;
        }

        private TabPage BuildItemsTab()
        {
            var page = new TabPage("热键项") { Padding = new Padding(3) };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(4, 4, 4, 4)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            _itemsPipe = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "调音管线: 读取中…", Tag = "apple:success" };

            var listCard = new AppleGroupBox { Text = "", Dock = DockStyle.Fill, Padding = new Padding(8, 10, 8, 8) };
            _list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                MultiSelect = false,
                HideSelection = false
            };
            _list.Columns.Add("名称", 130);
            _list.Columns.Add("类型", 84);
            _list.Columns.Add("热键", 96);
            _list.Columns.Add("目标设备（输出/麦克风/预设）", 200);
            _list.Columns.Add("关联麦克风", 160);
            _colPreset = _list.Columns.Add("调音预设", 145);
            _list.Columns.Add("调音链路", 165);
            _list.Columns.Add("状态", 110);
            _list.MouseClick += List_MouseClick;
            _list.DoubleClick += List_DoubleClick;
            _clickTimer.Tick += ClickTimer_Tick;
            listCard.Controls.Add(_list);
            layout.Controls.Add(listCard, 0, 0);
            layout.Controls.Add(_itemsPipe, 0, 2);

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 8, 0, 0)
            };
            var buttons = new (string Text, int W, string Style, Action Act)[]
            {
                ("添加", 78, AppleTheme.TagPrimary, () => AddItem()),
                ("编辑", 74, null, () => EditSelected()),
                ("删除", 74, AppleTheme.TagDestructive, () => DeleteSelected()),
                ("上移", 66, null, () => MoveSelected(-1)),
                ("下移", 66, null, () => MoveSelected(1)),
                ("执行选中", 96, AppleTheme.TagPrimary, () => RunSelected()),
                ("一键配对麦克风", 132, null, () => AutoPairMics()),
                ("另存为备份", 106, null, () => BackupConfig()),
            };
            foreach (var b in buttons)
            {
                var btn = new Button { Text = b.Text, Size = new Size(b.W, 32), Margin = new Padding(0, 0, 8, 0) };
                if (b.Style == AppleTheme.TagPrimary) AppleTheme.MarkPrimary(btn);
                else if (b.Style == AppleTheme.TagDestructive) AppleTheme.MarkDestructive(btn);
                var act = b.Act;
                btn.Click += (s, e) => act();
                flow.Controls.Add(btn);
            }
            layout.Controls.Add(flow, 0, 1);

            _hint = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = AppleTheme.TextSecondary,
                Tag = "apple:secondary",
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "提示：双击一行=编辑；按热键或点【执行选中】=立刻切换。"
            };
            layout.Controls.Add(_hint, 0, 3);

            page.Controls.Add(layout);
            RefreshItemsStatus();
            return page;
        }

        private Control BuildListPane(string title, out ListBox box, Action onDoubleClick)
        {
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 6, 0) };
            var lbl = new Label
            {
                Dock = DockStyle.Top,
                Height = 22,
                Text = title,
                ForeColor = Color.FromArgb(60, 60, 60)
            };
            var lb = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            lb.DoubleClick += (s, e) => onDoubleClick();
            panel.Controls.Add(lbl);
            panel.Controls.Add(lb);
            lbl.BringToFront();
            box = lb;
            return panel;
        }

        private void RefreshList()
        {
            if (_list == null) return;
            // 列名跟着链路走：内置模式是"调音预设"，外部 FxSound 才是 FxSound
            if (_colPreset != null)
                _colPreset.Text = IsBuiltinTune() ? "调音预设" : "FxSound 预设";
            int sel = SelectedIndex();
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var it in _items)
            {
                var lvi = new ListViewItem(it.Label);
                lvi.SubItems.Add(Kind.Display(it.Type));
                lvi.SubItems.Add(string.IsNullOrEmpty(it.Hotkey) ? "—" : it.Hotkey);
                lvi.SubItems.Add(TargetText(it));
                lvi.SubItems.Add(string.IsNullOrEmpty(it.Mic) ? "—" : it.Mic);
                lvi.SubItems.Add(FxText(it));
                lvi.SubItems.Add(it.Type == Kind.Audio ? ChainDisplay(it) : "—");
                lvi.SubItems.Add(StatusText(it));
                if (!string.IsNullOrEmpty(it.HotkeyError))
                    lvi.ForeColor = Color.Firebrick;
                else if (string.IsNullOrEmpty(it.Hotkey))
                    lvi.ForeColor = Color.DimGray;
                _list.Items.Add(lvi);
            }
            _list.EndUpdate();
            RefreshItemsStatus();
            if (sel >= 0 && sel < _list.Items.Count)
            {
                _list.Items[sel].Selected = true;
                _list.Items[sel].Focused = true;
            }
            else if (_list.Items.Count > 0)
            {
                _list.Items[0].Selected = true;
            }
        }

        private static string TargetText(HotkeyItem it)
        {
            switch (it.Type)
            {
                case Kind.Audio:
                case Kind.Mic:
                    return string.IsNullOrEmpty(it.Device) ? "—" : it.Device;
                case Kind.FxPreset:
                    return string.IsNullOrEmpty(it.Device) ? "—" : "预设: " + it.Device;
                default:
                    return "—";
            }
        }

        private static string FxText(HotkeyItem it)
        {
            if (it.Type == Kind.FxToggle) return "开 / 关";
            if (it.Type == Kind.FxPreset) return "预设: " + it.Device;
            if (it.Type != Kind.Audio) return "—";
            string s = "";
            if (it.FxPower == "on") s = "开";
            else if (it.FxPower == "off") s = "关";
            if (!string.IsNullOrEmpty(it.FxPreset)) s += (s == "" ? "" : " + ") + it.FxPreset;
            return s == "" ? "—" : s;
        }

        private static string StatusText(HotkeyItem it)
        {
            if (!string.IsNullOrEmpty(it.HotkeyError)) return "✗ " + it.HotkeyError;
            if (string.IsNullOrEmpty(it.Hotkey)) return "未设热键";
            return it.HotkeyRegistered ? "✓ 已启用" : "未启用";
        }

        private int SelectedIndex()
        {
            if (_list == null) return -1;
            if (_list.SelectedIndices.Count == 0) return -1;
            return _list.SelectedIndices[0];
        }

        private void List_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var info = _list.HitTest(e.Location);
            if (info.Item == null) return;
            if (!_settings.ClickRowRuns)
                return;
            // 用一个小延时区分“单击执行”和“双击编辑”
            _pendingClick = info.Item.Index;
            _clickTimer.Stop();
            _clickTimer.Start();
        }

        private void List_DoubleClick(object sender, EventArgs e)
        {
            _clickTimer.Stop();
            _pendingClick = -1;
            EditSelected();
        }

        private void ClickTimer_Tick(object sender, EventArgs e)
        {
            _clickTimer.Stop();
            int i = _pendingClick;
            _pendingClick = -1;
            if (i >= 0 && i < _items.Count)
                RunUserHotkey(_items[i]);
        }

        private void AddItem()
        {
            RefreshDevices();
            using (var dlg = new EditItemDialog(new HotkeyItem(), true, _outputs, _inputs, _presets, IsBuiltinTune(), TunePresetNames()))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _items.Add(dlg.Result);
                    SaveAndApply(false);
                    SelectRow(_items.Count - 1);
                    Report("已添加：" + dlg.Result.Label, false);
                }
            }
        }

        private void EditSelected()
        {
            int i = SelectedIndex();
            if (i < 0) { Report("先选中一行", true); return; }
            RefreshDevices();
            using (var dlg = new EditItemDialog(_items[i].Clone(), false, _outputs, _inputs, _presets, IsBuiltinTune(), TunePresetNames()))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _items[i] = dlg.Result;
                    SaveAndApply(false);
                    SelectRow(i);
                }
            }
        }

        private void SelectRow(int i)
        {
            if (i < 0 || i >= _list.Items.Count) return;
            _list.Items[i].Selected = true;
            _list.Items[i].Focused = true;
            _list.EnsureVisible(i);
        }

        private void DeleteSelected()
        {
            int i = SelectedIndex();
            if (i < 0) { Report("先选中一行", true); return; }
            var it = _items[i];
            if (MessageBox.Show(this, "删除「" + it.Label + "」？", "确认", MessageBoxButtons.OKCancel) != DialogResult.OK)
                return;
            _items.RemoveAt(i);
            SaveAndApply(false);
            if (_list.Items.Count > 0) SelectRow(Math.Min(i, _list.Items.Count - 1));
        }

        private void MoveSelected(int delta)
        {
            int i = SelectedIndex();
            if (i < 0) return;
            int j = i + delta;
            if (j < 0 || j >= _items.Count) return;
            var tmp = _items[i];
            _items[i] = _items[j];
            _items[j] = tmp;
            SaveAndApply(false);
            SelectRow(j);
        }

        private void RunSelected()
        {
            int i = SelectedIndex();
            if (i < 0) { Report("先选中一行", true); return; }
            RunUserHotkey(_items[i]);
        }

        private void AutoPairMics()
        {
            RefreshDevices();
            int n = 0;
            foreach (var it in _items)
            {
                if (it.Type != Kind.Audio) continue;
                if (!string.IsNullOrEmpty(it.Mic)) continue;
                string best = "";
                int bestScore = 0;
                foreach (var e in _inputs)
                {
                    int sc = DeviceMatch.Score(it.Device, e.Name);
                    if (sc > bestScore) { bestScore = sc; best = e.Name; }
                }
                if (bestScore >= 4) { it.Mic = best; n++; }
            }
            SaveAndApply(false);
            Report(n > 0 ? ("已自动配对 " + n + " 条输出设备的麦克风，请检查后微调") : "没能自动配对（设备名差异太大，请手动选）", n == 0);
        }

        /// <summary>
        /// 用户主动触发的执行入口（全局热键 / 列表双击 / 托盘「执行」）。
        /// 只有走这里的才算"用户手动切音频"，也才会让游戏跟随放手。
        /// 注意：游戏套用配置和游戏回退自己也是走 RunItem，绝不能算成手动——
        /// 否则游戏刚套用就把自己停掉了（实测踩过）。
        /// </summary>
        private void RunUserHotkey(HotkeyItem it)
        {
            if (it == null) return;
            if (it.Type == Kind.Audio) NoteManualAudioSwitch();
            // 切音频/切麦克风会做 COM 枚举、必要时起子进程（最坏 ~1 秒）。
            // 这些**绝不能跑在 UI 线程**：DLC 装的是系统级键盘钩子，钩子回调必须及时返回，
            // 否则按键会"卡住/丢掉 up 事件"（用户实测"按键下压没有回弹、顿一秒再跳"）。
            if (it.Type == Kind.Audio || it.Type == Kind.Mic)
            {
                var captured = it;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { RunItem(captured); }
                    catch (Exception ex) { Log.Write("热键执行异常: " + ex.Message); }
                });
                return;
            }
            RunItem(it);
        }

        private void RunItem(HotkeyItem it)
        {
            if (it == null) return;
            try
            {
                Log.Write("执行 [" + it.Label + "] 类型=" + it.Type +
                          " 设备=" + it.Device + " 麦克风=" + it.Mic +
                          " 预设=" + it.FxPreset + " 电源=" + it.FxPower);

                switch (it.Type)
                {
                    case Kind.Audio: DoAudio(it); break;
                    case Kind.Mic: DoMic(it); break;
                    case Kind.WallPause: DoWall("pause", "墙纸：已暂停"); break;
                    case Kind.WallPlay: DoWallPlay(); break;
                    // 停止 = 让 Wallpaper Engine 卸载当前壁纸（pause 只是冻住，显存照占）
                    case Kind.WallStop: DoWallStop(); break;
                    case Kind.FxToggle: DoFxToggle(); break;
                    case Kind.FxPreset: DoFxPreset(it.Device); break;
                    case Kind.Exec: DoExec(it); break;
                    default: Report("未知类型: " + it.Type, true); break;
                }
            }
            catch (Exception ex)
            {
                Report("执行出错: " + ex.Message, true);
            }
        }

        /// <summary>运行程序/命令：跑在后台线程，不占 UI；支持路径、快捷方式、网址和系统命令。</summary>
        private void DoExec(HotkeyItem it)
        {
            string cmd = (it.Cmd ?? "").Trim();
            if (cmd.Length == 0) { Report("运行命令：内容为空", true); return; }
            string work = (it.WorkDir ?? "").Trim();
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (cmd.IndexOf("://", StringComparison.Ordinal) > 0)
                    {
                        // 网址 / steam:// / ms-settings: 之类交给 shell
                        Process.Start(new ProcessStartInfo(cmd) { UseShellExecute = true });
                    }
                    else
                    {
                        string prog, args;
                        if (cmd.StartsWith("\""))
                        {
                            int q = cmd.IndexOf('"', 1);
                            if (q > 0) { prog = cmd.Substring(1, q - 1); args = cmd.Substring(q + 1).Trim(); }
                            else { prog = cmd; args = ""; }
                        }
                        else
                        {
                            int sp = cmd.IndexOf(' ');
                            prog = sp > 0 ? cmd.Substring(0, sp) : cmd;
                            args = sp > 0 ? cmd.Substring(sp + 1).Trim() : "";
                        }

                        bool looksFile = prog.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                      || prog.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                                      || prog.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                                      || prog.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
                        if (looksFile || File.Exists(prog))
                        {
                            string dir = work.Length > 0 ? work
                                       : (Path.IsPathRooted(prog) ? Path.GetDirectoryName(prog) : "");
                            var psi = new ProcessStartInfo(prog) { Arguments = args, UseShellExecute = true };
                            if (!string.IsNullOrEmpty(dir)) psi.WorkingDirectory = dir;
                            Process.Start(psi);
                        }
                        else
                        {
                            // 系统命令（shutdown -s -t 0 / explorer / taskkill ...）走 cmd，窗口隐藏
                            var psi = new ProcessStartInfo("cmd.exe", "/c " + cmd)
                            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                            if (work.Length > 0) psi.WorkingDirectory = work;
                            Process.Start(psi);
                        }
                    }
                    Log.Write("运行命令: " + cmd);
                }
                catch (Exception ex)
                {
                    Log.Write("运行命令失败: " + cmd + " → " + ex.Message);
                    Report("运行命令失败: " + ex.Message, true);
                }
            });
        }
    }
}
