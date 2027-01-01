using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace AudioMon3tr
{
    /// <summary>Wallpaper Engine 控制（-control pause / play / stop）。</summary>
    public static class WallpaperEngine
    {
        public static string Locate(string configured)
        {
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;

            var candidates = new System.Collections.Generic.List<string>();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    string steam = k != null ? k.GetValue("SteamPath") as string : null;
                    if (!string.IsNullOrEmpty(steam))
                        candidates.Add(Path.Combine(steam, @"steamapps\common\wallpaper_engine\wallpaper64.exe"));
                }
            }
            catch { }
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam"))
                {
                    string steam = k != null ? k.GetValue("InstallPath") as string : null;
                    if (!string.IsNullOrEmpty(steam))
                        candidates.Add(Path.Combine(steam, @"steamapps\common\wallpaper_engine\wallpaper64.exe"));
                }
            }
            catch { }
            foreach (string drive in Environment.GetLogicalDrives())
            {
                candidates.Add(Path.Combine(drive, @"SteamLibrary\steamapps\common\wallpaper_engine\wallpaper64.exe"));
                candidates.Add(Path.Combine(drive, @"Steam\steamapps\common\wallpaper_engine\wallpaper64.exe"));
                candidates.Add(Path.Combine(drive, @"Program Files (x86)\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe"));
            }
            foreach (string c in candidates)
            {
                try { if (File.Exists(c)) return c; } catch { }
            }
            return "";
        }

        /// <summary>
        /// 让 Wallpaper Engine 执行控制命令（pause / play / stop）。
        /// 踩过的坑：
        ///  1) 不能 fire-and-forget：用 UseShellExecute=false + 重定向 stdout 启动时，子进程会卡住不退出，
        ///     命令等于没送到，界面上却已经弹了"成功"——用户看到的就是"只报弹窗不工作"。
        ///  2) 改成 UseShellExecute=true（和手动敲命令一样），最多等 4 秒；
        ///     4 秒还没退就杀掉并如实报错，绝不假装成功。
        /// 注意：会阻塞调用线程（最多 4 s），必须在后台线程调用。
        /// </summary>
        public static bool Control(string exePath, string command, out string error)
        {
            error = "";
            string exe = Locate(exePath);
            if (string.IsNullOrEmpty(exe))
            {
                error = "找不到 wallpaper64.exe，请在「设置」里填路径";
                return false;
            }
            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
                    Arguments = "-control " + command
                };
                var p = Process.Start(psi);
                if (p == null)
                {
                    error = "启动 wallpaper64.exe 失败";
                    return false;
                }
                if (!p.WaitForExit(4000))
                {
                    try { p.Kill(); } catch { }
                    error = "Wallpaper Engine 没响应控制命令（主程序可能没在运行）";
                    return false;
                }
                if (p.ExitCode != 0)
                {
                    error = "Wallpaper Engine 返回错误码 " + p.ExitCode;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "调用 Wallpaper Engine 失败: " + ex.Message;
                return false;
            }
        }
    }
}
