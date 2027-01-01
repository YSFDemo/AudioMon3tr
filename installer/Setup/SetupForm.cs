using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3trSetup
{
    /// <summary>安装向导：欢迎 → 选项 → 进度 → 完成。</summary>
    internal sealed class SetupForm : Form
    {
        private readonly Panel _host = new Panel { Dock = DockStyle.Fill };
        private readonly Panel _bar = new Panel { Dock = DockStyle.Bottom, Height = 58 };
        private readonly Panel _header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Color.White };
        private readonly Label _title = new Label();
        private readonly Label _hdrTitle = new Label();
        private readonly Label _hdrSub = new Label();
        private readonly Button _next = new Button();
        private readonly Button _back = new Button();
        private readonly Button _cancel = new Button();

        // 选项页控件
        private TextBox _dir;
        private CheckBox _chkEapo;
        private CheckBox _chkAutoStart;
        private CheckBox _chkDesktop;

        // 进度页
        private ProgressBar _bar2;
        private TextBox _log;

        private Panel _pageWelcome, _pageOptions, _pageProgress, _pageDone;
        private Label _doneText;
        private CheckBox _chkLaunch;
        private bool _installing;
        private bool _installed;

        public SetupForm(string startPage = null)
        {
            Text = Path.GetFileNameWithoutExtension(Application.ExecutablePath) + " 安装向导";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(760, 520);
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9f);

            _host.BackColor = Color.White;
            _bar.BackColor = Color.FromArgb(243, 243, 245);
            _bar.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(208, 208, 212)))
                    e.Graphics.DrawLine(pen, 0, 0, _bar.Width, 0);
            };
            _header.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(214, 214, 218)))
                    e.Graphics.DrawLine(pen, 0, _header.Height - 1, _header.Width, _header.Height - 1);
            };
            _hdrTitle.AutoSize = true;
            _hdrTitle.Font = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold);
            _hdrTitle.ForeColor = Color.FromArgb(20, 20, 24);
            _hdrTitle.Location = new Point(22, 16);
            _hdrSub.AutoSize = true;
            _hdrSub.Font = new Font("Microsoft YaHei UI", 9f);
            _hdrSub.ForeColor = Color.FromArgb(90, 90, 98);
            _hdrSub.Location = new Point(24, 46);
            _header.Controls.Add(_hdrTitle);
            _header.Controls.Add(_hdrSub);

            Controls.Add(_host);
            Controls.Add(_bar);
            Controls.Add(_header);

            _next.Text = "下一步(N) >"; _next.Size = new Size(104, 30);
            _back.Text = "< 上一步(B)"; _back.Size = new Size(104, 30);
            _cancel.Text = "取消"; _cancel.Size = new Size(84, 30);
            _next.Click += (s, e) => OnNext();
            _back.Click += (s, e) => ShowPage(_pageOptions);
            _cancel.Click += (s, e) => Close();
            _bar.Controls.AddRange(new Control[] { _next, _back, _cancel });
            LayoutBar();

            BuildWelcome();
            BuildOptions();
            BuildProgress();
            BuildDone();
            ShowPage(_pageWelcome);

            // 底部按钮要在窗口真正有尺寸之后再摆一次，否则会按 0 宽度算，跑到屏幕外面
            Load += (s, e) => LayoutBar();
            SizeChanged += (s, e) => LayoutBar();

            // 自检/截图用：--page=options 直接把向导打到选项页
            if (string.Equals(startPage, "options", StringComparison.OrdinalIgnoreCase)) ShowPage(_pageOptions);
            else if (string.Equals(startPage, "done", StringComparison.OrdinalIgnoreCase)) ShowPage(_pageDone);
        }

        private void LayoutBar()
        {
            int w = _bar.Width > 50 ? _bar.Width : ClientSize.Width;
            int y = Math.Max(6, (_bar.Height - 30) / 2);
            int right = w - 16;
            // Inno 的顺序：… 上一步 下一步 取消（取消在最右）
            _cancel.Location = new Point(right - _cancel.Width, y);
            _next.Location = new Point(_cancel.Left - 8 - _next.Width, y);
            _back.Location = new Point(_next.Left - 8 - _back.Width, y);
        }

        private Label H1(string t, int x, int y)
        {
            var l = new Label
            {
                Text = t,
                Location = new Point(x, y),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
                ForeColor = Color.FromArgb(24, 24, 28)
            };
            return l;
        }

        private Label P(string t, int x, int y, int w)
        {
            var l = new Label
            {
                Text = t,
                Location = new Point(x, y),
                Size = new Size(w, 200),
                ForeColor = Color.FromArgb(64, 64, 72)
            };
            return l;
        }

        // ---------------- 页面 ----------------
        private void BuildWelcome()
        {
            _pageWelcome = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            _pageWelcome.Controls.Add(H1("安装 " + Program.AppName, 28, 26));
            _pageWelcome.Controls.Add(P(
                "这个安装包会装好：\r\n\r\n" +
                "  · 主程序 AudioMon3tr.exe（热键切音频 / 任务栏小组件 / 游戏跟随）\r\n" +
                "  · Equalizer APO（音频处理框架，装到 C:\\Program Files）\r\n" +
                "  · DSP 插件与调音配置\r\n" +
                "  · FluentFlyout（任务栏媒体小组件，可选）\r\n\r\n" +
                "安装完成后可以在「设置 → 应用」里卸载。", 28, 78, 660));
            _host.Controls.Add(_pageWelcome);
        }

        private void BuildOptions()
        {
            _pageOptions = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Visible = false };
            _pageOptions.Controls.Add(H1("安装选项", 28, 26));

            _pageOptions.Controls.Add(new Label { Text = "安装位置：", Location = new Point(28, 84), AutoSize = true });
            _dir = new TextBox { Location = new Point(120, 81), Width = 470, Text = Program.DefaultDir() };
            _pageOptions.Controls.Add(_dir);
            var browse = new Button { Text = "浏览…", Location = new Point(600, 79), Size = new Size(78, 27) };
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = _dir.Text })
                    if (d.ShowDialog(this) == DialogResult.OK) _dir.Text = d.SelectedPath;
            };
            _pageOptions.Controls.Add(browse);

            _chkEapo = new CheckBox
            {
                Text = "安装 Equalizer APO（音频效果框架；不装的话「内置 EQ / DSP 调音」用不了）",
                Location = new Point(28, 128),
                AutoSize = true,
                Checked = true
            };
            _chkAutoStart = new CheckBox
            {
                Text = "开机自动启动 AudioMon3tr（右下角托盘）",
                Location = new Point(28, 160),
                AutoSize = true,
                Checked = true
            };
            _chkDesktop = new CheckBox
            {
                Text = "在桌面创建快捷方式",
                Location = new Point(28, 192),
                AutoSize = true,
                Checked = true
            };
            _pageOptions.Controls.AddRange(new Control[] { _chkEapo, _chkAutoStart, _chkDesktop });
            _pageOptions.Controls.Add(P(
                "说明：Equalizer APO 需要管理员权限安装（本向导已带管理员权限）。\r\n" +
                "如果之前已经装过 Equalizer APO，这里不会重复安装。", 28, 236, 660));
            _host.Controls.Add(_pageOptions);
        }

        private void BuildProgress()
        {
            _pageProgress = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Visible = false };
            _pageProgress.Controls.Add(H1("正在安装…", 28, 26));
            _bar2 = new ProgressBar { Location = new Point(28, 78), Size = new Size(650, 18), Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25 };
            _log = new TextBox
            {
                Location = new Point(28, 108),
                Size = new Size(650, 270),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(250, 250, 252),
                Font = new Font("Consolas", 9f)
            };
            _pageProgress.Controls.Add(_bar2);
            _pageProgress.Controls.Add(_log);
            _host.Controls.Add(_pageProgress);
        }

        private void BuildDone()
        {
            _pageDone = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Visible = false };
            _pageDone.Controls.Add(H1("安装完成", 28, 26));
            _doneText = P("", 28, 80, 660);
            _chkLaunch = new CheckBox { Text = "立即启动 AudioMon3tr", Location = new Point(28, 260), AutoSize = true, Checked = true };
            _pageDone.Controls.Add(_doneText);
            _pageDone.Controls.Add(_chkLaunch);
            _host.Controls.Add(_pageDone);
        }

        private void ShowPage(Panel page)
        {
            foreach (var p in new[] { _pageWelcome, _pageOptions, _pageProgress, _pageDone })
                if (p != null) p.Visible = ReferenceEquals(p, page);

            _back.Visible = ReferenceEquals(page, _pageOptions);
            _cancel.Visible = !ReferenceEquals(page, _pageProgress) && !ReferenceEquals(page, _pageDone);
            _next.Visible = !ReferenceEquals(page, _pageProgress);

            if (ReferenceEquals(page, _pageWelcome))
            {
                _hdrTitle.Text = "欢迎使用 " + Program.AppName + " 安装向导";
                _hdrSub.Text = "这个向导将帮助你在电脑上安装 " + Program.AppName + " " + Program.AppVersion + "。";
            }
            else if (ReferenceEquals(page, _pageOptions))
            {
                _hdrTitle.Text = "选择安装选项";
                _hdrSub.Text = "请选择安装位置，以及要一起安装的组件。";
            }
            else if (ReferenceEquals(page, _pageProgress))
            {
                _hdrTitle.Text = "正在安装";
                _hdrSub.Text = "请稍候，安装程序正在复制文件并注册组件。";
            }
            else
            {
                _hdrTitle.Text = "完成 " + Program.AppName + " 安装";
                _hdrSub.Text = "安装已成功完成。";
            }

            if (ReferenceEquals(page, _pageDone))
            {
                _next.Text = "完成";
                _next.Visible = true;
            }
            else if (ReferenceEquals(page, _pageOptions)) _next.Text = "安装";
            else _next.Text = "下一步(N) >";
            LayoutBar();
        }

        private void OnNext()
        {
            if (_installing) return;

            if (ReferenceEquals(Current(), _pageWelcome)) { ShowPage(_pageOptions); return; }
            if (ReferenceEquals(Current(), _pageOptions)) { StartInstall(); return; }
            if (ReferenceEquals(Current(), _pageDone))
            {
                if (_chkLaunch.Checked)
                {
                    try
                    {
                        string exe = Path.Combine(_dir.Text.Trim(), Program.AppExeName);
                        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _dir.Text.Trim(), UseShellExecute = true });
                    }
                    catch (Exception ex) { Program.Log("启动失败: " + ex.Message); }
                }
                Close();
            }
        }

        private Panel Current()
        {
            foreach (var p in new[] { _pageWelcome, _pageOptions, _pageProgress, _pageDone })
                if (p != null && p.Visible) return p;
            return _pageWelcome;
        }

        private void Append(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            try
            {
                if (IsDisposed) return;
                if (InvokeRequired) { BeginInvoke(new Action<string>(Append), line); return; }
                _log.AppendText(line + "\r\n");
            }
            catch { }
        }

        // ---------------- 实际安装 ----------------
        private async void StartInstall()
        {
            string dir = _dir.Text.Trim();
            if (string.IsNullOrEmpty(dir)) { MessageBox.Show("请填写安装位置。"); return; }
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex) { MessageBox.Show("无法创建目录：" + ex.Message); return; }

            _installing = true;
            ShowPage(_pageProgress);
            _cancel.Enabled = false;
            Append("安装位置: " + dir);

            bool skipEapo = !_chkEapo.Checked;
            bool skipAuto = !_chkAutoStart.Checked;
            bool desktop = _chkDesktop.Checked;

            string err = null;
            await Task.Run(() =>
            {
                try
                {
                    Append("释放安装内容…");
                    string temp = Program.TempPayload(out _);
                    Append("已释放到: " + temp);

                    Program.KillApp();
                    Append("已结束正在运行的实例（如果有）");

                    string ps1 = Path.Combine(temp, "install.ps1");
                    if (!File.Exists(ps1)) throw new InvalidOperationException("安装包缺少 install.ps1");

                    var sb = new StringBuilder();
                    sb.Append("-NoProfile -ExecutionPolicy Bypass -File \"").Append(ps1).Append("\"");
                    sb.Append(" -InstallDir \"").Append(dir).Append("\" -NoPrompt");
                    if (skipEapo) sb.Append(" -SkipEapo");
                    if (skipAuto) sb.Append(" -SkipAutostart");

                    Append("运行安装脚本…");
                    Program.Log("powershell " + sb);
                    using (var p = Process.Start(new ProcessStartInfo("powershell.exe", sb.ToString())
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        WorkingDirectory = temp
                    }))
                    {
                        p.OutputDataReceived += (s, e) => Append(e.Data);
                        p.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Append("[err] " + e.Data); };
                        p.BeginOutputReadLine();
                        p.BeginErrorReadLine();
                        p.WaitForExit();
                        if (p.ExitCode != 0) throw new InvalidOperationException("安装脚本返回 " + p.ExitCode);
                    }

                    Append("登记卸载信息…");
                    // 把本安装器复制成卸载器，放进安装目录
                    string self = Application.ExecutablePath;
                    string unins = Path.Combine(dir, "Uninstall.exe");
                    try
                    {
                        if (!string.Equals(self, unins, StringComparison.OrdinalIgnoreCase))
                        {
                            if (File.Exists(unins)) File.Delete(unins);
                            File.Copy(self, unins, true);
                        }
                    }
                    catch (Exception ex) { Append("[warn] 复制卸载器失败: " + ex.Message); }

                    long size = Program.DirSize(dir);
                    Program.WriteUninstallEntry(dir, size);

                    Append("创建快捷方式…");
                    Program.CreateShortcuts(dir);
                    if (!desktop)
                    {
                        try
                        {
                            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                                                    Program.AppName + ".lnk");
                            if (File.Exists(d)) File.Delete(d);
                        }
                        catch { }
                    }

                    Append("清理临时文件…");
                    try { Directory.Delete(temp, true); } catch { }
                    Append("完成。");
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                    Program.Log("安装失败: " + ex);
                }
            });

            _installing = false;
            _installed = err == null;
            _bar2.Style = ProgressBarStyle.Continuous;
            _bar2.Value = 100;
            _cancel.Enabled = true;

            if (_installed)
            {
                _doneText.Text = "已安装到：\r\n" + dir + "\r\n\r\n" +
                                 "可以在「设置 → 应用 → 已安装的应用」里找到并卸载它。\r\n" +
                                 "如果 Equalizer APO 是这次新装的，建议重启一次电脑。";
                ShowPage(_pageDone);
            }
            else
            {
                MessageBox.Show(this, "安装失败：\r\n" + err + "\r\n\r\n详细信息见:\r\n" + System.IO.Path.GetTempPath() + "AudioMon3tr-setup.log",
                                "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                ShowPage(_pageOptions);
            }
        }
    }
}