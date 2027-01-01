using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3tr
{
    /// <summary>
    /// 「电源计划」页：直接读写联想拯救者（Legion）的性能模式（Fn+Q 那几档）。
    ///
    /// 背景（见 F:\DSH\nixiang\lenovo_fnq\FnQ_分析与工具说明.md）：
    ///   · 联想把档位放在 root\WMI 的单实例类 LENOVO_GAMEZONE_DATA 里，
    ///     方法 GetSmartFanMode / SetSmartFanMode，出参入参都是 Data(UInt32)；
    ///   · 必须对「实例」调用，对类调用一律「无效的方法参数」；
    ///   · **这套 WMI 只有管理员能访问**（Medium 令牌 ExecQuery 返回 0 条/拒绝访问），
    ///     所以本程序已改成 requireAdministrator + 登录计划任务自启。
    ///
    /// 线程契约（用户铁律）：
    ///   · UI 线程只做「读控件写控件」，WMI 查询/切换一律 Task.Run；
    ///   · 电源热键用**独立的** HotkeyManager，避免动到主热键表；
    ///   · 结果通过 Ui(...) 回填。
    /// </summary>
    public partial class MainForm
    {
        // ---- 控件 ----
        private DataGridView _powerGrid;
        private Label _lblPowerNow;
        private TextBox _txtPowerCycle;
        private Button _btnPowerCycleRec;
        private TextBox _txtPowerCapture;
        private Label _lblPowerHint;
        private Timer _powerStatusTimer;

        // ---- 状态 ----
        private int _powerCurrent = LegionPower.Unknown;
        private double? _powerCpuTemp;
        private double? _powerGpuTemp;
        private HotkeyManager _powerHotkeys;
        private bool _powerCapturing;          // 正在录制「某一行」的热键
        private bool _powerCapturingCycle;     // 正在录制「循环切换」的热键

        private const string PowerColMode = "模式";
        private const string PowerColValue = "值";
        private const string PowerColKey = "热键";
        private const string PowerColCycle = "参与循环";
        private const string PowerColDesc = "说明";

        private TabPage BuildPowerTab()
        {
            var page = new TabPage("电源计划") { Padding = new Padding(3), AutoScroll = true };

            var lblHead = new Label
            {
                Text = "这台电脑（联想拯救者）的性能模式。Fn+Q 由 BIOS/EC 直接切档，程序只能读写同一套模式值；\r\n" +
                       "本程序以管理员身份运行，所以能直接读改写（普通权限下联想这套 WMI 是拒绝访问的）。",
                Location = new Point(20, 12),
                AutoSize = true,
                ForeColor = Color.FromArgb(90, 90, 90)
            };
            page.Controls.Add(lblHead);

            _lblPowerNow = new Label
            {
                Text = "当前模式：读取中…",
                Location = new Point(20, 52),
                AutoSize = true,
                Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold)
            };
            page.Controls.Add(_lblPowerNow);

            _powerGrid = new DataGridView
            {
                Location = new Point(20, 78),
                Size = new Size(950, 190),
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = AppleTheme.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None
            };
            _powerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = PowerColMode, HeaderText = "模式", Width = 110, ReadOnly = true });
            _powerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = PowerColValue, HeaderText = "值", Width = 60, ReadOnly = true });
            _powerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = PowerColKey, HeaderText = "热键（可录制/手填，空=不绑）", Width = 190, ReadOnly = true });
            _powerGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = PowerColCycle, HeaderText = "参与循环", Width = 80 });
            _powerGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = PowerColDesc, HeaderText = "说明", Width = 480, ReadOnly = true });
            _powerGrid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 248, 248);
            page.Controls.Add(_powerGrid);

            // ---- 循环切换 ----
            var grpCycle = new AppleGroupBox
            {
                Text = "循环切换（按一次换下一档）",
                Location = new Point(20, 280),
                Size = new Size(950, 86)
            };
            var lblCycle = new Label { Text = "循环热键：", Location = new Point(20, 26), AutoSize = true };
            grpCycle.Controls.Add(lblCycle);

            _txtPowerCycle = new TextBox
            {
                Location = new Point(92, 23),
                Width = 180,
                ReadOnly = true,
                TextAlign = HorizontalAlignment.Center
            };
            grpCycle.Controls.Add(_txtPowerCycle);

            _btnPowerCycleRec = new Button { Text = "录制循环热键", Location = new Point(282, 21), Size = new Size(110, 28) };
            _btnPowerCycleRec.Click += (s, e) => StartPowerCapture(false);
            grpCycle.Controls.Add(_btnPowerCycleRec);
            grpCycle.Controls.Add(new Label
            {
                Text = "（例如 Ctrl+Alt+Q；录制后点「保存并生效」）",
                Location = new Point(402, 27),
                AutoSize = true,
                ForeColor = Color.FromArgb(120, 120, 120)
            });
            page.Controls.Add(grpCycle);

            // 录制缓冲：用可见的只读框接收按键（否则按键会被别的控件吃掉）
            _txtPowerCapture = new TextBox
            {
                Location = new Point(20, 386),
                Width = 180,
                ReadOnly = true,
                BackColor = AppleTheme.InputBg,
                ForeColor = AppleTheme.Text,
                Text = "点这里再按键…",
                TextAlign = HorizontalAlignment.Center
            };
            _txtPowerCapture.KeyDown += PowerCapture_KeyDown;
            page.Controls.Add(_txtPowerCapture);

            var btnRowKey = new Button { Text = "给选中行录制热键", Location = new Point(204, 384), Size = new Size(140, 28) };
            btnRowKey.Click += (s, e) => StartPowerCapture(true);
            page.Controls.Add(btnRowKey);

            var btnClearRowKey = new Button { Text = "清除选中行热键", Location = new Point(354, 384), Size = new Size(130, 28) };
            btnClearRowKey.Click += (s, e) => ClearSelectedPowerKey();
            page.Controls.Add(btnClearRowKey);

            // ---- 按钮行 ----
            var btnRefresh = new Button { Text = "刷新状态", Location = new Point(20, 424), Size = new Size(100, 30) };
            btnRefresh.Click += (s, e) => RefreshPowerAsync(true);
            page.Controls.Add(btnRefresh);

            var btnSwitch = new Button { Text = "立刻切到选中档", Location = new Point(124, 424), Size = new Size(130, 30) };
            btnSwitch.Click += (s, e) => SwitchToSelectedPowerMode();
            page.Controls.Add(btnSwitch);

            var btnNext = new Button { Text = "循环下一档", Location = new Point(264, 424), Size = new Size(110, 30) };
            btnNext.Click += (s, e) => CyclePowerMode();
            page.Controls.Add(btnNext);

            var btnSave = AppleTheme.MarkPrimary(new Button { Text = "保存并生效", Location = new Point(384, 424), Size = new Size(120, 32) });
            btnSave.Click += (s, e) => SavePowerPage();
            page.Controls.Add(btnSave);

            _lblPowerHint = new Label
            {
                Text = "提示：热键要「保存并生效」后才会重新挂载；切换失败会显示原因（多半是没以管理员运行）。",
                Location = new Point(20, 466),
                AutoSize = true,
                ForeColor = Color.FromArgb(120, 120, 120)
            };
            page.Controls.Add(_lblPowerHint);

            // 状态面板每秒只读刷新（读的是缓存的字段，不碰 WMI）
            _powerStatusTimer = new Timer { Interval = 3000 };
            _powerStatusTimer.Tick += (s, e) =>
            {
                if (IsDisposed || Disposing) { _powerStatusTimer.Stop(); return; }
                if (_tabs != null && _tabs.SelectedTab == page) RefreshPowerStatusLabel();
            };
            _powerStatusTimer.Start();

            LoadPowerFromSettings();
            return page;
        }

        // ================= 设置 ↔ 界面 =================

        private void LoadPowerFromSettings()
        {
            if (_powerGrid == null) return;

            var cycle = LegionPower.ParseCycle(_settings.PowerCycleModes);
            var keys = LegionPower.ParseModeHotkeys(_settings.PowerModeHotkeys);

            _powerGrid.Rows.Clear();
            foreach (var m in LegionPower.Modes)
            {
                string hotkey = "";
                keys.TryGetValue(m.Value, out hotkey);
                int idx = _powerGrid.Rows.Add(
                    m.Name,
                    m.Value.ToString(),
                    hotkey ?? "",
                    cycle.Contains(m.Value),
                    m.Desc);
                if (m.Value == 255) _powerGrid.Rows[idx].Cells[PowerColDesc].Value = m.Desc + "（部分机型会被固件映射到 224 超能档）";
            }

            _txtPowerCycle.Text = string.IsNullOrEmpty(_settings.PowerCycleHotkey) ? "" : _settings.PowerCycleHotkey;
            UpdatePowerCyclePretty();
        }

        private void UpdatePowerCyclePretty()
        {
            if (_txtPowerCycle == null) return;
            string raw = _settings.PowerCycleHotkey ?? "";
            if (string.IsNullOrWhiteSpace(raw)) { _txtPowerCycle.Text = ""; return; }
            var spec = HotkeyUtil.Parse(raw);
            _txtPowerCycle.Text = spec.Ok ? spec.Pretty : raw;   // Pretty 是人类可读写法
        }

        private void SavePowerPage()
        {
            if (_powerGrid == null) return;

            var order = new List<int>();
            var map = new Dictionary<int, string>();
            foreach (DataGridViewRow row in _powerGrid.Rows)
            {
                int val;
                if (!int.TryParse(Convert.ToString(row.Cells[PowerColValue].Value), out val)) continue;
                string hk = Convert.ToString(row.Cells[PowerColKey].Value) ?? "";
                if (!string.IsNullOrWhiteSpace(hk)) map[val] = hk.Trim();
                if (Convert.ToBoolean(row.Cells[PowerColCycle].Value ?? false)) order.Add(val);
            }

            _settings.PowerCycleModes = LegionPower.FormatCycle(order);
            _settings.PowerModeHotkeys = LegionPower.FormatModeHotkeys(map);
            _settings.PowerCycleHotkey = (_settings.PowerCycleHotkey ?? "").Trim();

            try
            {
                Config.Save(_configPath, _items, _settings);
            }
            catch (Exception ex)
            {
                Report("保存电源设置失败: " + ex.Message, true);
                return;
            }

            RebindPowerHotkeys();
            Log.Write("电源计划: 设置已保存（循环=" + _settings.PowerCycleHotkey + "，参与循环=" + _settings.PowerCycleModes +
                      "，单档热键=" + (_settings.PowerModeHotkeys.Length == 0 ? "无" : _settings.PowerModeHotkeys) + "）");
            Report("电源设置已保存并生效", false);
        }

        // ================= 录制 =================

        private void StartPowerCapture(bool forRow)
        {
            if (forRow && (_powerGrid == null || _powerGrid.SelectedRows.Count == 0))
            {
                Report("先在上面的表格里选一行", true);
                return;
            }

            _powerCapturing = forRow;
            _powerCapturingCycle = !forRow;
            _txtPowerCapture.Text = forRow ? "按键（Esc 取消）…" : "按键（Esc 取消）…";
            _txtPowerCapture.Focus();
            _txtPowerCapture.SelectAll();
        }

        private void PowerCapture_KeyDown(object sender, KeyEventArgs e)
        {
            if (!_powerCapturing && !_powerCapturingCycle) return;

            e.Handled = true;
            e.SuppressKeyPress = true;

            if (e.KeyCode == Keys.Escape)
            {
                _powerCapturing = false;
                _powerCapturingCycle = false;
                _txtPowerCapture.Text = "点这里再按键…";
                return;
            }

            // 纯修饰键不算
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu ||
                e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin || e.KeyCode == Keys.None)
                return;

            string hotkey = HotkeyUtil.FromKeyEvent(e.KeyData);
            var spec = HotkeyUtil.Parse(hotkey);
            if (!spec.Ok)
            {
                Report("这个按键组合不能用: " + spec.Error, true);
                return;
            }

            if (_powerCapturingCycle)
            {
                _settings.PowerCycleHotkey = spec.Pretty;   // 存可读写法，Parse 时也能认
                _txtPowerCycle.Text = spec.Pretty;
                _powerCapturingCycle = false;
                Log.Write("电源计划: 循环热键录制为 " + spec.Pretty + "（点「保存并生效」后挂载）");
            }
            else if (_powerCapturing)
            {
                if (_powerGrid.SelectedRows.Count > 0)
                {
                    var row = _powerGrid.SelectedRows[0];
                    row.Cells[PowerColKey].Value = spec.Pretty;
                    Log.Write("电源计划: 档位 " + row.Cells[PowerColValue].Value + "（" + row.Cells[PowerColMode].Value +
                              "）热键录制为 " + spec.Pretty);
                }
                _powerCapturing = false;
            }

            _txtPowerCapture.Text = "点这里再按键…";
        }

        private void ClearSelectedPowerKey()
        {
            if (_powerGrid == null || _powerGrid.SelectedRows.Count == 0) return;
            _powerGrid.SelectedRows[0].Cells[PowerColKey].Value = "";
        }

        // ================= 读取 / 切换 =================

        private void RefreshPowerAsync(bool report)
        {
            Task.Run(() =>
            {
                string err;
                int mode = LegionPower.GetMode(out err);
                double? cpu = LegionPower.GetTemp(true, out _);
                double? gpu = LegionPower.GetTemp(false, out _);

                Ui(() =>
                {
                    if (mode == LegionPower.Unknown)
                    {
                        _lblPowerNow.Text = "当前模式：读不到（" + (err ?? "未知原因") + "）";
                        if (report) Report("读电源模式失败: " + (err ?? "未知原因"), true);
                        return;
                    }

                    _powerCurrent = mode;
                    _powerCpuTemp = cpu;
                    _powerGpuTemp = gpu;
                    MarkCurrentPowerRow(mode);
                    RefreshPowerStatusLabel();
                    if (report) Report("当前电源模式：" + LegionPower.NameOf(mode), false);
                });
            });
        }

        private void RefreshPowerStatusLabel()
        {
            if (_lblPowerNow == null) return;
            string name = _powerCurrent == LegionPower.Unknown ? "读取中…" : LegionPower.NameOf(_powerCurrent) + "（值 " + _powerCurrent + "）";
            string temps = "";
            if (_powerCpuTemp.HasValue) temps += "  CPU " + _powerCpuTemp.Value.ToString("0") + "℃";
            if (_powerGpuTemp.HasValue) temps += "  GPU " + _powerGpuTemp.Value.ToString("0") + "℃";
            _lblPowerNow.Text = "当前模式：" + name + temps;
        }

        private void MarkCurrentPowerRow(int mode)
        {
            if (_powerGrid == null) return;
            foreach (DataGridViewRow row in _powerGrid.Rows)
            {
                int val;
                if (!int.TryParse(Convert.ToString(row.Cells[PowerColValue].Value), out val)) continue;
                bool isCur = val == mode;
                row.DefaultCellStyle.Font = new Font(Font, isCur ? FontStyle.Bold : FontStyle.Regular);
                row.DefaultCellStyle.BackColor = isCur ? Color.FromArgb(255, 248, 220) : Color.White;
            }
            _powerGrid.Invalidate();
        }

        private void SwitchToSelectedPowerMode()
        {
            if (_powerGrid == null || _powerGrid.SelectedRows.Count == 0)
            {
                Report("先在上面的表格里选一行", true);
                return;
            }
            int val;
            if (!int.TryParse(Convert.ToString(_powerGrid.SelectedRows[0].Cells[PowerColValue].Value), out val)) return;
            ApplyPowerMode(val, "切换到「" + LegionPower.NameOf(val) + "」");
        }

        private void ApplyPowerMode(int mode, string what)
        {
            Task.Run(() =>
            {
                int actual;
                string err;
                bool ok = LegionPower.SetMode(mode, out actual, out err);

                Ui(() =>
                {
                    if (ok)
                    {
                        _powerCurrent = actual;
                        MarkCurrentPowerRow(actual);
                        RefreshPowerStatusLabel();
                        string note = actual != mode ? "（固件实际落到 " + LegionPower.NameOf(actual) + "）" : "";
                        Log.Write("电源计划: " + what + " 成功" + (actual != mode ? "，实际=" + actual : ""));
                        Report(what + " 成功" + note, false);
                    }
                    else
                    {
                        Log.Write("电源计划: " + what + " 失败: " + (err ?? "未知原因"));
                        Report("切换失败: " + (err ?? "未知原因"), true);
                    }
                });
            });
        }

        private void CyclePowerMode()
        {
            if (_powerCurrent == LegionPower.Unknown)
            {
                // 还不知道当前档：先读一次，再循环
                Task.Run(() =>
                {
                    string err;
                    int cur = LegionPower.GetMode(out err);
                    Ui(() =>
                    {
                        if (cur == LegionPower.Unknown)
                        {
                            Report("读不到当前模式，无法循环: " + (err ?? "未知原因"), true);
                            return;
                        }
                        _powerCurrent = cur;
                        MarkCurrentPowerRow(cur);
                        RefreshPowerStatusLabel();
                        StepPowerCycle();
                    });
                });
                return;
            }
            StepPowerCycle();
        }

        private void StepPowerCycle()
        {
            var order = LegionPower.ParseCycle(_settings.PowerCycleModes);
            if (order.Count == 0)
            {
                Report("没有勾选「参与循环」的档位，先在表格里勾上再保存", true);
                return;
            }
            int next = LegionPower.NextInCycle(_powerCurrent, order);
            ApplyPowerMode(next, "循环切到「" + LegionPower.NameOf(next) + "」");
        }

        // ================= 热键 =================

        /// <summary>挂载电源热键（独立于主热键表，避免影响音频切换热键）。启动时与保存后调用。</summary>
        internal void RebindPowerHotkeys()
        {
            try
            {
                if (_powerHotkeys == null) _powerHotkeys = new HotkeyManager();
                _powerHotkeys.UnregisterAll();

                int ok = 0;
                if (!string.IsNullOrWhiteSpace(_settings.PowerCycleHotkey))
                {
                    string err;
                    if (_powerHotkeys.Register(_settings.PowerCycleHotkey, () => CyclePowerMode(), out err)) ok++;
                    else Log.Write("电源热键失败 [循环切换 " + _settings.PowerCycleHotkey + "]: " + err);
                }

                var map = LegionPower.ParseModeHotkeys(_settings.PowerModeHotkeys);
                foreach (var kv in map)
                {
                    int mode = kv.Key;
                    string hotkey = kv.Value;
                    if (string.IsNullOrWhiteSpace(hotkey)) continue;
                    string err;
                    if (_powerHotkeys.Register(hotkey, () => ApplyPowerMode(mode, "热键切到「" + LegionPower.NameOf(mode) + "」"), out err)) ok++;
                    else Log.Write("电源热键失败 [" + LegionPower.NameOf(mode) + " " + hotkey + "]: " + err);
                }

                Log.Write("挂载电源热键: 成功 " + ok + " 条");
            }
            catch (Exception ex)
            {
                Log.Write("挂载电源热键失败: " + ex.Message);
            }
        }
    }
}
