using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace AudioMon3tr
{
    /// <summary>
    /// 卸载器：能清"当前版本"和"以前版本"（老 AudioMon3tr / HotkeysPro 留下的东西）。
    /// 为什么需要：改过好几次名，注册表自启、快捷方式、EAPO 配置、数据目录都可能有两份；
    /// 光靠安装包的卸载器只会删它自己装的文件，老的会残留（甚至还在开机自启）。
    /// </summary>
    internal static class Uninstaller
    {
        /// <summary>列出会被清理的项目（给人看的清单）。</summary>
        public static string Preview(bool purge)
        {
            var sb = new StringBuilder();
            sb.AppendLine("将清理：");
            sb.AppendLine("  · 开机自启项：AudioMon3tr / HotkeysPro");
            sb.AppendLine("  · 开始菜单 / 桌面快捷方式（两套名字）");
            sb.AppendLine("  · 「应用和功能」里的卸载登记（两套）");
            sb.AppendLine("  · Equalizer APO 里我们写的链路（Include + 链路文件 + fxdsp_vst.dll）");
            sb.AppendLine("  · 老版本残留目录：%LOCALAPPDATA%\\Programs\\HotkeysPro、<安装盘>\\HotkeysPro");
            if (purge)
            {
                sb.AppendLine("  · 用户数据：%APPDATA%\\AudioMon3tr、%APPDATA%\\HotkeysPro、");
                sb.AppendLine("              %ProgramData%\\AudioMon3tr、%ProgramData%\\HotkeysPro");
            }
            else
            {
                sb.AppendLine("  （用户数据保留：配置/预设/歌词。想全删用 --purge）");
            }
            sb.AppendLine("  · 程序目录本身");
            return sb.ToString();
        }

        public static string Run(bool purge, bool silent, string selfDir, bool deleteSelf = true)
        {
            var log = new StringBuilder();
            void Step(string msg)
            {
                log.AppendLine(msg);
                Log.Write("[卸载] " + msg);
            }

            try
            {
                // 1) 自启项
                using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (run != null)
                        foreach (string name in new[] { "AudioMon3tr", "HotkeysPro" })
                        {
                            if (run.GetValue(name) != null)
                            {
                                run.DeleteValue(name, false);
                                Step("删除自启项: " + name);
                            }
                        }
                }

                // 2) 快捷方式（开始菜单 + 桌面，两套名字）
                foreach (string dir in new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                })
                {
                    foreach (string pat in new[] { "AudioMon3tr*.lnk", "HotkeysPro*.lnk", "AudioMon3tr 音频管家*.lnk" })
                    {
                        try
                        {
                            foreach (string f in Directory.GetFiles(dir, pat))
                            {
                                File.Delete(f);
                                Step("删除快捷方式: " + f);
                            }
                        }
                        catch { }
                    }
                    // 开始菜单里可能有同名文件夹
                    foreach (string folder in new[] { "AudioMon3tr 音频管家", "AudioMon3tr", "HotkeysPro" })
                    {
                        try
                        {
                            string p = Path.Combine(dir, folder);
                            if (Directory.Exists(p)) { Directory.Delete(p, true); Step("删除开始菜单文件夹: " + p); }
                        }
                        catch { }
                    }
                }

                // 3) 「应用和功能」登记
                foreach (string sub in new[] { "AudioMon3tr", "HotkeysPro" })
                {
                    try
                    {
                        using (var k = Registry.CurrentUser.OpenSubKey(
                            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + sub, true))
                        {
                            if (k != null)
                            {
                                Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + sub, false);
                                Step("删除卸载登记: " + sub);
                            }
                        }
                    }
                    catch { }
                }

                // 4) Equalizer APO 链路
                try
                {
                    string cfgDir = EqualizerApo.LocateConfigDir();
                    if (!string.IsNullOrEmpty(cfgDir))
                    {
                        string main = Path.Combine(cfgDir, "config.txt");
                        if (File.Exists(main))
                        {
                            var keep = new List<string>();
                            bool changed = false;
                            foreach (string line in File.ReadAllLines(main))
                            {
                                string t = line.Trim();
                                if (t.StartsWith("Include:", StringComparison.OrdinalIgnoreCase) &&
                                    (t.IndexOf("AudioMon3tr.txt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     t.IndexOf("HotkeysPro.txt", StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    changed = true;
                                    continue;
                                }
                                keep.Add(line);
                            }
                            if (changed)
                            {
                                File.WriteAllText(main, string.Join("\r\n", keep), new UTF8Encoding(false));
                                Step("从 Equalizer APO 的 config.txt 移除我们的 Include");
                            }
                        }
                        foreach (string f in new[] { "AudioMon3tr.txt", "HotkeysPro.txt" })
                        {
                            string p = Path.Combine(cfgDir, f);
                            if (File.Exists(p)) { File.Delete(p); Step("删除链路文件: " + p); }
                        }
                        string vst = Path.Combine(Path.GetDirectoryName(cfgDir) ?? cfgDir, "VSTPlugins", "fxdsp_vst.dll");
                        if (File.Exists(vst)) { File.Delete(vst); Step("删除插件: " + vst); }
                    }
                }
                catch (Exception ex) { log.AppendLine("清理 EAPO 失败: " + ex.Message); }

                // 5) 数据目录
                if (purge)
                {
                    foreach (string d in new[]
                    {
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioMon3tr"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HotkeysPro"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AudioMon3tr"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HotkeysPro")
                    })
                    {
                        try
                        {
                            if (Directory.Exists(d)) { Directory.Delete(d, true); Step("删除数据目录: " + d); }
                        }
                        catch (Exception ex) { log.AppendLine("删除失败 " + d + ": " + ex.Message); }
                    }
                }

                // 6) 找并删老版本目录（HotkeysPro / 老 AudioMon3tr）
                var dirs = new List<string>();
                foreach (string d in new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "HotkeysPro"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "AudioMon3tr"),
                })
                    if (Directory.Exists(d) && !SameDir(d, selfDir)) dirs.Add(d);

                string parent = Path.GetDirectoryName(selfDir);
                if (!string.IsNullOrEmpty(parent))
                {
                    foreach (string name in new[] { "HotkeysPro", "AudioMon3tr" })
                    {
                        string sib = Path.Combine(parent, name);
                        if (Directory.Exists(sib) && !SameDir(sib, selfDir)) dirs.Add(sib);
                    }
                }

                foreach (string d in dirs)
                {
                    try
                    {
                        foreach (var p in Process.GetProcesses())
                        {
                            try
                            {
                                if (p.MainModule != null && p.MainModule.FileName.StartsWith(d, StringComparison.OrdinalIgnoreCase))
                                    p.Kill();
                            }
                            catch { }
                        }
                        System.Threading.Thread.Sleep(300);
                        Directory.Delete(d, true);
                        Step("删除老版本目录: " + d);
                    }
                    catch (Exception ex) { log.AppendLine("删除目录失败 " + d + ": " + ex.Message); }
                }

                // 7) 删自己：拷到临时目录，延迟删除整个程序目录（本进程 exe 正在被占用）
                if (deleteSelf) try
                {
                    string self = Path.Combine(selfDir, "AudioMon3tr.exe");
                    string tmp = Path.Combine(Path.GetTempPath(), "AudioMon3tr-uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                    if (File.Exists(self)) File.Copy(self, tmp, true);
                    var psi = new ProcessStartInfo(tmp,
                        "--uninstall-final \"" + selfDir + "\"")
                    { UseShellExecute = false, CreateNoWindow = true };
                    Process.Start(psi);
                    Step("已启动自删除进程（会在几秒后删掉程序目录）");
                }
                catch (Exception ex) { log.AppendLine("自删除失败: " + ex.Message); }

                return log.ToString();
            }
            catch (Exception ex)
            {
                return "卸载出错: " + ex.Message + "\n" + log;
            }
        }

        /// <summary>删完目录后退出（由主进程拷出来的临时副本执行）。</summary>
        public static void FinalDelete(string dir)
        {
            try
            {
                Process.GetCurrentProcess().WaitForExit(200);
                for (int i = 0; i < 30; i++)
                {
                    try
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                        break;
                    }
                    catch { System.Threading.Thread.Sleep(300); }
                }
            }
            catch { }
        }

        private static bool SameDir(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'),
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }
}
