using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace AudioMon3tr
{
    /// <summary>
    /// 开机自启。
    ///
    /// 历史做法是写 HKCU\...\Run 的 "AudioMon3tr" 值 → 启动时不会弹 UAC（因为程序是普通权限）。
    /// 现在程序改成 requireAdministrator（要调联想的 WMI 切电源模式），
    /// HKCU Run 启动会每次弹一次 UAC，所以改用**计划任务**：
    ///   - 触发：当前用户登录时（延迟 10 秒，等音频/网络就绪）
    ///   - 权限：HighestAvailable（管理员，静默，不弹 UAC）
    ///   - 隐藏：任务不显示控制台窗口
    /// 每次启动也会顺手把旧的 Run 值删掉，避免出现"两个都启动、撞单实例"。
    /// </summary>
    public static class AutoStart
    {
        public const string TaskName = "AudioMon3trBoot";
        public const string RunLevelUser = "user";   // 普通权限（不弹 UAC，调电源/写 APO 会失败）
        public const string RunLevelAdmin = "admin"; // 管理员最高权限（推荐）
        public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RunValueName = "AudioMon3tr";
        private const int LogonDelaySeconds = 10;

        public static string ExePath
        {
            get
            {
                try { return Process.GetCurrentProcess().MainModule.FileName; }
                catch { return System.Windows.Forms.Application.ExecutablePath; }
            }
        }

        private static string ExeDir
        {
            get { try { return Path.GetDirectoryName(ExePath); } catch { return ""; } }
        }

        private static string UserIdentity
        {
            get { return Environment.UserDomainName + "\\" + Environment.UserName; }
        }

        // ------------------------------------------------------------ 查询

        /// <summary>计划任务是否已注册（不判断启用状态）。</summary>
        public static bool IsTaskInstalled()
        {
            string output;
            return RunSchtasks("/Query /TN \"" + TaskName + "\"", out output) == 0;
        }

        /// <summary>当前是否开着开机自启（任务存在，或旧的 Run 值还在）。</summary>
        public static bool IsEnabled()
        {
            if (IsTaskInstalled()) return true;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                    return k != null && k.GetValue(RunValueName) != null;
            }
            catch { return false; }
        }

        /// <summary>给界面显示的一句话状态。</summary>
        public static string Describe()
        {
            bool task = IsTaskInstalled();
            bool run;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                    run = k != null && k.GetValue(RunValueName) != null;
            }
            catch { run = false; }
            if (task && !run) return "已启用（计划任务 " + TaskName + "，登录时以管理员静默启动）";
            if (task && run) return "已启用（计划任务 + 旧 Run 项并存，建议点一次“保存并生效”清理）";
            if (run) return "已启用（旧的 Run 注册表项；重新保存后会改用计划任务）";
            return "未启用";
        }

        // ------------------------------------------------------------ 设置

        /// <summary>开启/关闭开机自启。返回 false 时 error 里是原因。</summary>
        public static bool Set(bool on, out string error)
        {
            return Set(on, RunLevelAdmin, out error);
        }

        /// <summary>开启/关闭开机自启，并指定运行档位（user/admin）。</summary>
        public static bool Set(bool on, string runLevel, out string error)
        {
            error = "";
            if (on)
            {
                if (!InstallTask(runLevel, out error)) return false;
                RemoveLegacyRun();
                return true;
            }
            RemoveLegacyRun();
            if (IsTaskInstalled()) RemoveTask(out error);
            return true;
        }

        /// <summary>把运行档位归一化成 user/admin。</summary>
        public static string NormalizeLevel(string level)
        {
            string v = (level ?? "").Trim().ToLowerInvariant();
            return v == RunLevelUser || v == "normal" || v == "limited" ? RunLevelUser : RunLevelAdmin;
        }

        public static bool InstallTask(out string error)
        {
            return InstallTask(RunLevelAdmin, out error);
        }

        /// <summary>注册计划任务；runLevel=user 时不提权（登录按普通权限启动）。</summary>
        public static bool InstallTask(string runLevel, out string error)
        {
            error = "";
            string exe = ExePath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { error = "找不到当前程序路径"; return false; }

            string xmlPath = Path.Combine(Path.GetTempPath(), "AudioMon3trBoot.xml");
            try
            {
                File.WriteAllText(xmlPath, BuildTaskXml(exe, NormalizeLevel(runLevel)), Encoding.Unicode);
                string output;
                int code = RunSchtasks("/Create /F /TN \"" + TaskName + "\" /XML \"" + xmlPath + "\"", out output);
                if (code != 0)
                {
                    error = "创建计划任务失败（退出码 " + code + "）：" + Compact(output);
                    return false;
                }
                Log.Write("开机自启: 已注册计划任务 " + TaskName + "（登录时以"
                          + (NormalizeLevel(runLevel) == RunLevelUser ? "普通权限" : "管理员权限") + "静默启动）");
                return true;
            }
            catch (Exception ex)
            {
                error = "创建计划任务异常：" + ex.Message;
                return false;
            }
            finally
            {
                try { File.Delete(xmlPath); } catch { }
            }
        }

        public static bool RemoveTask(out string error)
        {
            error = "";
            string output;
            int code = RunSchtasks("/Delete /F /TN \"" + TaskName + "\"", out output);
            if (code != 0) { error = "删除计划任务失败：" + Compact(output); return false; }
            Log.Write("开机自启: 已删除计划任务 " + TaskName);
            return true;
        }

        /// <summary>删掉旧的 HKCU Run 值（从旧版本升级上来的清理）。</summary>
        public static void RemoveLegacyRun()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (k != null && k.GetValue(RunValueName) != null)
                    {
                        k.DeleteValue(RunValueName, false);
                        Log.Write("开机自启: 已删除旧的 Run 注册表项（改用计划任务）");
                    }
                }
            }
            catch { }
        }

        /// <summary>旧的 HKCU Run 自启项是否还在。</summary>
        public static bool IsLegacyRunEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                    return k != null && k.GetValue(RunValueName) != null;
            }
            catch { return false; }
        }

        /// <summary>
        /// 从旧版本升级上来时做一次迁移：旧 Run 项还开着、计划任务还没装 → 装计划任务并删掉 Run 项。
        /// 目的：保留用户"开机自启"的意愿，同时换成管理员静默启动（Run 项以普通权限起，写不了配置）。
        /// </summary>
        public static void MigrateIfNeeded()
        {
            try
            {
                if (!IsLegacyRunEnabled()) return;
                if (IsTaskInstalled()) { RemoveLegacyRun(); return; }
                string error;
                if (InstallTask(out error))
                {
                    RemoveLegacyRun();
                    Log.Write("开机自启: 已从旧的 Run 项迁移到计划任务（登录后静默以管理员启动）");
                }
                else
                {
                    Log.Write("开机自启迁移失败（旧的 Run 项保留）: " + error);
                }
            }
            catch (Exception ex) { Log.Write("开机自启迁移异常: " + ex.Message); }
        }

        // ------------------------------------------------------------ 内部

        private static string BuildTaskXml(string exe, string runLevel)
        {
            string user = UserIdentity;
            string dir = ExeDir;
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n");
            sb.Append("<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n");
            sb.Append("  <RegistrationInfo>\r\n");
            sb.Append("    <Author>AudioMon3tr</Author>\r\n");
            sb.Append("    <Description>AudioMon3tr 音频管家——登录时静默启动到托盘</Description>\r\n");
            sb.Append("  </RegistrationInfo>\r\n");
            sb.Append("  <Triggers>\r\n");
            sb.Append("    <LogonTrigger>\r\n");
            sb.Append("      <Enabled>true</Enabled>\r\n");
            sb.Append("      <UserId>").Append(XmlEscape(user)).Append("</UserId>\r\n");
            sb.Append("      <Delay>PT").Append(LogonDelaySeconds).Append("S</Delay>\r\n");
            sb.Append("    </LogonTrigger>\r\n");
            sb.Append("  </Triggers>\r\n");
            sb.Append("  <Principals>\r\n");
            sb.Append("    <Principal id=\"Author\">\r\n");
            sb.Append("      <UserId>").Append(XmlEscape(user)).Append("</UserId>\r\n");
            sb.Append("      <LogonType>InteractiveToken</LogonType>\r\n");
            sb.Append("      <RunLevel>").Append(NormalizeLevel(runLevel) == RunLevelUser ? "LeastPrivilege" : "HighestAvailable").Append("</RunLevel>\r\n");
            sb.Append("    </Principal>\r\n");
            sb.Append("  </Principals>\r\n");
            sb.Append("  <Settings>\r\n");
            sb.Append("    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n");
            sb.Append("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n");
            sb.Append("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n");
            sb.Append("    <AllowHardTerminate>false</AllowHardTerminate>\r\n");
            sb.Append("    <StartWhenAvailable>false</StartWhenAvailable>\r\n");
            sb.Append("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n");
            sb.Append("    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\r\n");
            sb.Append("    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n");
            sb.Append("    <Enabled>true</Enabled>\r\n");
            sb.Append("    <Hidden>true</Hidden>\r\n");
            sb.Append("    <RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n");
            sb.Append("    <WakeToRun>false</WakeToRun>\r\n");
            sb.Append("    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n");
            sb.Append("    <Priority>7</Priority>\r\n");
            sb.Append("  </Settings>\r\n");
            sb.Append("  <Actions Context=\"Author\">\r\n");
            sb.Append("    <Exec>\r\n");
            sb.Append("      <Command>").Append(XmlEscape(exe)).Append("</Command>\r\n");
            sb.Append("      <Arguments>--tray</Arguments>\r\n");
            sb.Append("      <WorkingDirectory>").Append(XmlEscape(dir)).Append("</WorkingDirectory>\r\n");
            sb.Append("    </Exec>\r\n");
            sb.Append("  </Actions>\r\n");
            sb.Append("</Task>\r\n");
            return sb.ToString();
        }

        private static string XmlEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        private static int RunSchtasks(string args, out string output)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(8000))
                    {
                        try { p.Kill(); } catch { }
                        output = "schtasks 超时";
                        return -1;
                    }
                    output = (stdout + " " + stderr).Trim();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -2;
            }
        }

        private static string Compact(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 300 ? s.Substring(0, 300) + "…" : s;
        }
    }
}
