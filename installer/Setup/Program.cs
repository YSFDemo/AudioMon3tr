using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AudioMon3trSetup
{
    /// <summary>
    /// AudioMon3tr 标准安装向导（2026-11-05 取代原来的"launcher + payload.zip 拼尾巴"）。
    ///
    /// 形态和普通软件安装包一致：
    ///   欢迎 → 安装选项（目录 / 组件）→ 安装进度 → 完成
    /// 安装后出现在「应用和功能」里，自带卸载（本 exe 加 --uninstall）。
    ///
    /// 实现上复用 install.ps1（Equalizer APO / VST / FluentFlyout / 默认配置那些逻辑不变），
    /// 向导只负责界面、目录、注册表项和快捷方式；卸载是本程序自己删（不弹 PowerShell 窗口）。
    /// </summary>
    internal static class Program
    {
        internal const string AppName = "AudioMon3tr 音频管家";
        internal const string AppVersion = "1.0.0";
        internal const string AppExeName = "AudioMon3tr.exe";
        internal const string Publisher = "self-made";
        internal const string Version = "1.0.0";

        private static string LogPath = Path.Combine(Path.GetTempPath(), "AudioMon3tr-setup.log");

        internal static void Log(string m)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss") + "  " + m + Environment.NewLine); } catch { }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Log("=== 安装器启动 === 参数: " + string.Join(" ", args));

            bool uninstall = Array.Exists(args, a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase));
            bool silent = Array.Exists(args, a => string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                                                   string.Equals(args[0], "--silent", StringComparison.OrdinalIgnoreCase));

            // 自检用：只解包不安装，把解出来的目录写到一个 txt 里（WinExe 没有控制台）
            if (Array.Exists(args, a => string.Equals(a, "--extract-only", StringComparison.OrdinalIgnoreCase)))
            {
                string report = Path.Combine(Path.GetTempPath(), "AudioMon3tr-setup-extract.txt");
                try { File.WriteAllText(report, TempPayload(out _)); }
                catch (Exception ex) { File.WriteAllText(report, "ERR " + ex.Message); }
                return;
            }

            if (uninstall)
            {
                if (!silent && MessageBox.Show("确定要卸载 " + AppName + " 吗？\n\n会删除程序文件和快捷方式，" +
                                               "音频设置（Equalizer APO 里的配置）会保留。",
                                               "卸载 " + AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                using (var f = new UninstallForm()) Application.Run(f);
                return;
            }

            using (var f = new SetupForm(ArgValue(args, "--page=")))
                Application.Run(f);
        }

        internal static string ArgValue(string[] args, string prefix)
        {
            foreach (string a in args)
                if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return a.Substring(prefix.Length).Trim();
            return null;
        }

        // ---------------- 公共小工具 ----------------
        internal static string DefaultDir()
        {
            // 作者机：装在自己的音频软件目录下；别人的机器没有 F 盘就退回 %LOCALAPPDATA%
            if (Directory.Exists(@"F:\")) return @"F:\自制切音频\AudioMon3tr";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                "Programs", "AudioMon3tr");
        }

        internal static string TempPayload(out string zipPath)
        {
            string temp = Path.Combine(Path.GetTempPath(), "AudioMon3tr_setup_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(temp);
            zipPath = Path.Combine(temp, "payload.zip");

            var asm = Assembly.GetExecutingAssembly();
            string resName = null;
            foreach (string n in asm.GetManifestResourceNames())
                if (n.EndsWith("payload.zip", StringComparison.OrdinalIgnoreCase)) { resName = n; break; }
            if (resName == null) throw new InvalidOperationException("安装包损坏：找不到内嵌载荷。");

            using (Stream s = asm.GetManifestResourceStream(resName))
            using (FileStream fs = File.Create(zipPath))
                s.CopyTo(fs);

            ZipFile.ExtractToDirectory(zipPath, temp, true);
            try { File.Delete(zipPath); } catch { }
            return temp;
        }

        internal static void KillApp()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("AudioMon3tr"))
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
            catch { }
        }

        // ---------------- 注册表 / 快捷方式 ----------------
        internal static string UninstallKey
        {
            get { return @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AudioMon3tr"; }
        }

        internal static void WriteUninstallEntry(string dir, long sizeBytes)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                if (k == null) return;
                string exe = Path.Combine(dir, "Uninstall.exe");
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", Publisher);
                k.SetValue("DisplayIcon", Path.Combine(dir, AppExeName));
                k.SetValue("InstallLocation", dir);
                k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall /S");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, sizeBytes / 1024), RegistryValueKind.DWord);
            }
        }

        internal static void RemoveUninstallEntry()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        }

        internal static void MakeShortcut(string lnkPath, string target, string workDir, string args = "")
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                object sh = Activator.CreateInstance(t);
                dynamic d = sh;
                dynamic sc = d.CreateShortcut(lnkPath);
                sc.TargetPath = target;
                if (!string.IsNullOrEmpty(workDir)) sc.WorkingDirectory = workDir;
                if (!string.IsNullOrEmpty(args)) sc.Arguments = args;
                sc.Save();
                System.Runtime.InteropServices.Marshal.ReleaseComObject(sh);
            }
            catch (Exception ex) { Log("建快捷方式失败: " + ex.Message); }
        }

        internal static string StartMenuDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AudioMon3tr");
        }

        internal static void CreateShortcuts(string dir)
        {
            string exe = Path.Combine(dir, AppExeName);
            try
            {
                Directory.CreateDirectory(StartMenuDir());
                MakeShortcut(Path.Combine(StartMenuDir(), AppName + ".lnk"), exe, dir);
                MakeShortcut(Path.Combine(StartMenuDir(), "卸载 " + AppName + ".lnk"),
                             Path.Combine(dir, "Uninstall.exe"), dir, "--uninstall");
                MakeShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                                          AppName + ".lnk"), exe, dir);
            }
            catch (Exception ex) { Log("创建快捷方式失败: " + ex.Message); }
        }

        internal static void RemoveShortcuts()
        {
            try
            {
                string sm = StartMenuDir();
                if (Directory.Exists(sm)) Directory.Delete(sm, true);
                string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                                           AppName + ".lnk");
                if (File.Exists(desk)) File.Delete(desk);
            }
            catch { }
        }

        internal static long DirSize(string dir)
        {
            long n = 0;
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    try { n += new FileInfo(f).Length; } catch { }
            }
            catch { }
            return n;
        }
    }
}
