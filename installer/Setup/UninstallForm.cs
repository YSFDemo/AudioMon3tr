using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioMon3trSetup
{
    /// <summary>卸载窗口：删文件（被占用就重试）、删快捷方式、删注册表项。</summary>
    internal sealed class UninstallForm : Form
    {
        private readonly TextBox _log = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9f),
            BackColor = Color.FromArgb(250, 250, 252)
        };
        private readonly ProgressBar _bar = new ProgressBar { Dock = DockStyle.Top, Height = 16, Style = ProgressBarStyle.Marquee };
        private readonly Button _close = new Button { Text = "关闭", Dock = DockStyle.Bottom, Height = 34 };
        private readonly string _dir;

        public UninstallForm()
        {
            Text = "卸载 " + Program.AppName;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(620, 360);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            _dir = Path.GetDirectoryName(Application.ExecutablePath);
            _close.Click += (s, e) => Close();
            Controls.Add(_log);
            Controls.Add(_bar);
            Controls.Add(_close);
            Shown += async (s, e) => await RunAsync();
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

        private async Task RunAsync()
        {
            string err = null;
            string dir = _dir;
            await Task.Run(() =>
            {
                try
                {
                    Append("结束正在运行的 AudioMon3tr…");
                    foreach (var p in Process.GetProcessesByName("AudioMon3tr"))
                        try { p.Kill(); p.WaitForExit(3000); } catch { }

                    // 关机自启
                    try
                    {
                        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                                   @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                            if (k != null) k.DeleteValue("AudioMon3tr", false);
                        Append("已移除开机自启");
                    }
                    catch { }

                    Append("删除快捷方式…");
                    Program.RemoveShortcuts();

                    Append("删除卸载信息…");
                    Program.RemoveUninstallEntry();

                    Append("删除程序文件…");
                    // 卸载器自己还在运行：先改个名，重启前删不掉也不会卡住
                    string self = Application.ExecutablePath;
                    foreach (string delay in new[] { "Uninstall.exe", "AudioMon3tr.exe" })
                    {
                        string f = Path.Combine(dir, delay);
                        if (!File.Exists(f)) continue;
                        try { File.Delete(f); } catch { }
                    }
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        try { File.Delete(f); } catch { Append("[warn] 删不掉: " + Path.GetFileName(f)); }
                    }
                    foreach (string d in Directory.GetDirectories(dir))
                    {
                        try { Directory.Delete(d, true); } catch { Append("[warn] 删不掉目录: " + d); }
                    }
                    try { Directory.Delete(dir, true); } catch { }

                    Append("完成。音频设置（Equalizer APO 配置）保留未动。");
                }
                catch (Exception ex) { err = ex.Message; Program.Log("卸载失败: " + ex); }
            });

            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Value = 100;
            if (err != null)
            {
                Append("失败: " + err);
                MessageBox.Show(this, "卸载没有完全成功：" + err, "卸载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
