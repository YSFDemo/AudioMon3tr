using System;
using Microsoft.Win32;

namespace AudioMon3tr
{
    /// <summary>
    /// 自检：Equalizer APO 是否真的"挂"在当前默认输出设备上。
    ///
    /// 为什么需要：花再这类 USB 设备重新枚举后端点 GUID 会变，
    /// 而 EAPO 的设备注册还留在老 GUID 上 → 链路文件写得再好也**完全没生效**
    /// （2026-11-17 踩过：13 kHz 直接 −30 dB、VST 心跳空白、改参数没反应）。
    /// </summary>
    internal static class EapoCheck
    {
        /// <summary>返回 null 表示正常；否则返回给人看的提示。</summary>
        public static string Run()
        {
            try
            {
                string id = AudioEndpoints.GetDefaultId(EDataFlow.eRender);
                if (string.IsNullOrEmpty(id)) return null;      // 读不到就别乱报
                string guid = LastGuid(id);
                if (string.IsNullOrEmpty(guid)) return null;

                bool childApo;
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO\Child APOs\" + guid))
                    childApo = k != null;

                bool fxOk = false;
                using (var k = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\" + guid + @"\FxProperties"))
                {
                    if (k != null)
                    {
                        foreach (string n in k.GetValueNames())
                        {
                            string v = k.GetValue(n) as string;
                            if (v != null && v.IndexOf("EACD2258", StringComparison.OrdinalIgnoreCase) >= 0)
                            { fxOk = true; break; }
                        }
                    }
                }

                if (childApo && fxOk) return null;

                Log.Write("EAPO 自检: 未挂载（ChildAPOs=" + childApo + ", FxProperties=" + fxOk + ", 设备=" + guid + "）");
                return "Equalizer APO 没挂到当前输出设备（换 USB 口 / 重装驱动后常见）——" +
                       "内置链路不会生效。右键托盘 →「修复 Equalizer APO 挂载」会自动修。";
            }
            catch (Exception ex) { Log.Write("EAPO 自检异常: " + ex.Message); return null; }
        }

        /// <summary>重跑 EAPO 安装器（静默），它会给所有设备重新挂 APO。</summary>
        public static string Fix()
        {
            try
            {
                string setup = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "HotkeysPro", "EqualizerAPO-x64-1.4.2.exe");
                if (!System.IO.File.Exists(setup)) return "找不到 Equalizer APO 安装器：" + setup;

                var psi = new System.Diagnostics.ProcessStartInfo(setup, "/S") { UseShellExecute = true };
                var p = System.Diagnostics.Process.Start(psi);
                if (p == null) return "启动 Equalizer APO 安装器失败";
                p.WaitForExit(180000);
                Log.Write("EAPO 自检: 已重跑安装器，退出码 " + p.ExitCode);
                return "已重跑 Equalizer APO 安装器（重新挂载所有设备）";
            }
            catch (Exception ex)
            {
                Log.Write("EAPO 修复失败: " + ex.Message);
                return "修复失败：" + ex.Message;
            }
        }

        /// <summary>{0.0.0.00000000}.{f70f1bcd-...} → {f70f1bcd-...}</summary>
        private static string LastGuid(string id)
        {
            int k = id.LastIndexOf("}.{", StringComparison.Ordinal);
            if (k < 0) return id.StartsWith("{") ? id : "{" + id.Trim('{', '}') + "}";
            return "{" + id.Substring(k + 2).Trim('{', '}') + "}";
        }
    }
}
