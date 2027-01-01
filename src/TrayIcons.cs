using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioMon3tr
{
    public class TrayIconEntry
    {
        public string Key = "";            // 注册表子键名
        public string Exe = "";            // 解析后的完整路径
        public string Name = "";           // 显示名
        public string Publisher = "";
        public bool Promoted = false;      // true = 显示在任务栏；false = 收进溢出区
        public override string ToString() { return Name; }
    }

    /// <summary>
    /// 任务栏"后台图标"管理：读写 HKCU\Control Panel\NotifyIconSettings（Win11 的托盘登记表）。
    /// IsPromoted=1 → 常驻显示在任务栏；没有/0 → 收进"隐藏的图标"溢出里。
    /// </summary>
    public static class TrayIcons
    {
        private const string Root = @"Control Panel\NotifyIconSettings";

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHGetKnownFolderPath(ref Guid rfid, uint flags, IntPtr token, out IntPtr path);

        /// <summary>把 {6D809377-...}\Foo\bar.exe 这种写法解析成 C:\Program Files\Foo\bar.exe。</summary>
        private static string Resolve(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            try
            {
                if (raw.StartsWith("{"))
                {
                    int end = raw.IndexOf('}');
                    if (end > 0)
                    {
                        string guidText = raw.Substring(0, end + 1);
                        string rest = raw.Substring(end + 1).TrimStart('\\');
                        Guid g;
                        if (Guid.TryParse(guidText, out g))
                        {
                            IntPtr p;
                            if (SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out p) == 0 && p != IntPtr.Zero)
                            {
                                string basePath = Marshal.PtrToStringUni(p);
                                Marshal.FreeCoTaskMem(p);
                                if (!string.IsNullOrEmpty(basePath))
                                    return Path.Combine(basePath, rest);
                            }
                        }
                    }
                }
                return raw;
            }
            catch { return raw; }
        }

        public static List<TrayIconEntry> Load()
        {
            var list = new List<TrayIconEntry>();
            try
            {
                using (var root = Registry.CurrentUser.OpenSubKey(Root))
                {
                    if (root == null) return list;
                    foreach (string key in root.GetSubKeyNames())
                    {
                        try
                        {
                            using (var k = root.OpenSubKey(key))
                            {
                                if (k == null) continue;
                                string exe = Resolve(k.GetValue("ExecutablePath") as string ?? "");
                                if (string.IsNullOrEmpty(exe)) continue;
                                object promoted = k.GetValue("IsPromoted");
                                var e = new TrayIconEntry
                                {
                                    Key = key,
                                    Exe = exe,
                                    Name = Path.GetFileNameWithoutExtension(exe),
                                    Publisher = k.GetValue("Publisher") as string ?? "",
                                    Promoted = promoted is int && (int)promoted != 0
                                };
                                if (string.IsNullOrWhiteSpace(e.Name)) e.Name = exe;
                                list.Add(e);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex) { Log.Write("读托盘图标列表失败: " + ex.Message); }

            // 同一个 exe 可能有多条（不同 UID），合并显示：只要有一条 promoted 就算显示
            var merged = new Dictionary<string, TrayIconEntry>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var e in list)
            {
                TrayIconEntry have;
                if (merged.TryGetValue(e.Exe, out have))
                {
                    have.Promoted = have.Promoted || e.Promoted;
                    if (string.IsNullOrEmpty(have.Publisher)) have.Publisher = e.Publisher;
                }
                else
                {
                    merged[e.Exe] = e;
                    order.Add(e.Exe);
                }
            }
            var result = new List<TrayIconEntry>();
            foreach (string k in order) result.Add(merged[k]);
            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>把所有属于这个 exe 的登记项设成显示/隐藏。</summary>
        public static bool SetVisible(string exe, bool visible)
        {
            try
            {
                List<string> keys = new List<string>();
                using (var root = Registry.CurrentUser.OpenSubKey(Root))
                {
                    if (root == null) return false;
                    foreach (string key in root.GetSubKeyNames())
                    {
                        using (var k = root.OpenSubKey(key))
                        {
                            if (k == null) continue;
                            string e = Resolve(k.GetValue("ExecutablePath") as string ?? "");
                            if (string.Equals(e, exe, StringComparison.OrdinalIgnoreCase)) keys.Add(key);
                        }
                    }
                }
                foreach (string key in keys)
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + key, true))
                    {
                        if (k == null) continue;
                        if (visible) k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                        else { try { k.DeleteValue("IsPromoted", false); } catch { } }
                    }
                }
                return keys.Count > 0;
            }
            catch (Exception ex) { Log.Write("设置托盘图标失败 [" + exe + "]: " + ex.Message); return false; }
        }

        /// <summary>重启资源管理器让改动生效。</summary>
        public static bool RestartExplorer()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("explorer"))
                {
                    try { p.Kill(); } catch { }
                }
                System.Threading.Thread.Sleep(1200);
                try { Process.Start("explorer.exe"); } catch { }
                Log.Write("已重启资源管理器");
                return true;
            }
            catch (Exception ex) { Log.Write("重启资源管理器失败: " + ex.Message); return false; }
        }
    }
}
