using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace AudioMon3tr
{
    /// <summary>
    /// 和 Equalizer APO 对接：定位它的配置目录、把我们生成的配置写进去。
    ///
    /// Equalizer APO 是现成的签名 APO（跑在 audiodg.exe 里），配置文件是纯文本，
    /// 配置目录里的文件一改它就会自动重载 —— 所以我们只需要写文件，不用自己写 DSP、
    /// 也不用装虚拟声卡。
    /// </summary>
    public static class EqualizerApo
    {
        /// <summary>EAPO 配置文件里我们要写的那个文件名（它自己的 config.txt 里用 Include 引进来）。</summary>
        public const string OurFileName = "AudioMon3tr.txt";

        /// <summary>找 Equalizer APO 的配置目录；没安装返回空字符串。</summary>
        public static string LocateConfigDir()
        {
            // ① 注册表里它有记录安装时选的配置路径
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO"))
                {
                    if (k != null)
                    {
                        string p = k.GetValue("ConfigPath") as string;
                        if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return p;
                    }
                }
            }
            catch { }
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\EqualizerAPO"))
                {
                    if (k != null)
                    {
                        string p = k.GetValue("ConfigPath") as string;
                        if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return p;
                    }
                }
            }
            catch { }

            // ② 常见安装位置
            string[] cands =
            {
                @"C:\Program Files\EqualizerAPO\config",
                @"C:\Program Files (x86)\EqualizerAPO\config"
            };
            foreach (string c in cands)
                try { if (Directory.Exists(c)) return c; } catch { }
            return "";
        }

        public static bool Installed { get { return LocateConfigDir().Length > 0; } }

        public static string OurConfigPath
        {
            get
            {
                string d = LocateConfigDir();
                return d.Length == 0 ? "" : Path.Combine(d, OurFileName);
            }
        }

        /// <summary>读一下当前写进去的内容（给界面显示"上次写入"用）。</summary>
        public static string ReadOurConfig()
        {
            try
            {
                string p = OurConfigPath;
                if (p.Length == 0 || !File.Exists(p)) return "";
                return File.ReadAllText(p, Encoding.UTF8);
            }
            catch { return ""; }
        }

        /// <summary>
        /// 把配置写进去。返回 null=成功，否则错误说明。
        /// 会顺手确认 EAPO 的 config.txt 里有 Include 我们的文件（没有就追加一行）。
        /// </summary>
        public static string Write(string content)
        {
            string dir = LocateConfigDir();
            if (dir.Length == 0)
                return "没检测到 Equalizer APO。请先安装 Equalizer APO（官网 sourceforge / GitHub），安装时勾选要处理的输出设备。";

            try
            {
                Directory.CreateDirectory(dir);
                string ours = Path.Combine(dir, OurFileName);
                File.WriteAllText(ours, content, new UTF8Encoding(false));

                // 确保 config.txt 引用了我们，并清掉改名之前留下的 Include: HotkeysPro.txt
                // 为什么必须清：老 Include 指向的那份链是"EQ + ReaComp"，我们还写了一份"fxdsp"，
                // 两条链同时挂到同一台设备上 → 双重处理，声音发闷（2026-11-16 用户实测"关掉软件就清脆"）。
                string main = Path.Combine(dir, "config.txt");
                string text = File.Exists(main) ? File.ReadAllText(main) : "";
                bool changed = false;

                var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                var kept = new List<string>();
                foreach (string ln in lines)
                {
                    string t2 = ln.Trim();
                    if (t2.StartsWith("Include:", StringComparison.OrdinalIgnoreCase) &&
                        t2.IndexOf("HotkeysPro.txt", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        changed = true;
                        continue;      // 丢掉老版本的 Include
                    }
                    kept.Add(ln);
                }
                text = string.Join("\r\n", kept);

                if (text.IndexOf("Include: " + OurFileName, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    var sb = new StringBuilder(text);
                    if (sb.Length > 0 && !text.EndsWith("\n")) sb.Append("\r\n");
                    sb.Append("# ---- AudioMon3tr 调音（自动添加，勿删） ----\r\n");
                    sb.Append("Include: ").Append(OurFileName).Append("\r\n");
                    text = sb.ToString();
                    changed = true;
                }
                if (changed) File.WriteAllText(main, text, new UTF8Encoding(false));

                // 老链路文件改名留档，别让它再被 EAPO 手工 Include 回去
                try
                {
                    string legacy = Path.Combine(dir, "HotkeysPro.txt");
                    if (File.Exists(legacy)) File.Move(legacy, legacy + ".legacy-bak", true);
                }
                catch { }
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "没有权限写 Equalizer APO 的配置目录（" + dir + "）。请以管理员身份运行 AudioMon3tr。";
            }
            catch (Exception ex)
            {
                return "写入 Equalizer APO 配置失败：" + ex.Message;
            }
        }

        /// <summary>状态描述（给界面显示）。</summary>
        public static string Describe()
        {
            string dir = LocateConfigDir();
            if (dir.Length == 0) return "未安装 Equalizer APO（内置调音不可用，当前仍走 FxSound）";
            string ours = Path.Combine(dir, OurFileName);
            return "Equalizer APO 已找到：" + dir + (File.Exists(ours) ? "（我们的配置已写入）" : "（尚未写入配置）");
        }

        // ---------------- 自动下载 + 启动安装 ----------------

        /// <summary>安装包下载地址（SourceForge 官方项目页，会自动重定向到镜像）。</summary>
        public const string DownloadUrl =
            "https://sourceforge.net/projects/equalizerapo/files/1.4.2/EqualizerAPO-x64-1.4.2.exe/download";

        public const string InstallerFileName = "EqualizerAPO-x64-1.4.2.exe";

        public static string InstallerPath { get { return Path.Combine(Tuning.Folder, InstallerFileName); } }

        public static bool InstallerReady
        {
            get
            {
                try
                {
                    var fi = new FileInfo(InstallerPath);
                    return fi.Exists && fi.Length > 3 * 1024 * 1024;
                }
                catch { return false; }
            }
        }

        /// <summary>
        /// 下载安装包。progress 参数是 (已下载字节, 总字节)，总字节未知时为 -1。
        /// 返回 true 表示下载完成且校验通过（MZ 头 + 体积合理）。
        /// </summary>
        public static bool DownloadInstaller(Action<long, long> progress, out string error)
        {
            error = "";
            string tmp = InstallerPath + ".part";
            try
            {
                Directory.CreateDirectory(Tuning.Folder);
                if (File.Exists(tmp)) File.Delete(tmp);

                using (var http = new System.Net.Http.HttpClient())
                {
                    http.Timeout = TimeSpan.FromMinutes(5);
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("AudioMon3tr/1.0");
                    using (var resp = http.GetAsync(DownloadUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).Result)
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            error = "下载失败：HTTP " + (int)resp.StatusCode + " " + resp.ReasonPhrase;
                            return false;
                        }
                        long total = resp.Content.Headers.ContentLength.HasValue
                                     ? resp.Content.Headers.ContentLength.Value : -1;

                        using (var src = resp.Content.ReadAsStreamAsync().Result)
                        using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            byte[] buf = new byte[81920];
                            long got = 0;
                            int n;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0)
                            {
                                dst.Write(buf, 0, n);
                                got += n;
                                if (progress != null) progress(got, total);
                            }
                        }
                    }
                }

                var fi = new FileInfo(tmp);
                if (fi.Length < 3 * 1024 * 1024)
                {
                    error = "下载到的文件只有 " + (fi.Length / 1024) + " KB，不像安装包（可能被镜像页替换了）";
                    try { File.Delete(tmp); } catch { }
                    return false;
                }
                using (var fs = File.OpenRead(tmp))
                {
                    int b0 = fs.ReadByte(), b1 = fs.ReadByte();
                    if (b0 != 'M' || b1 != 'Z')
                    {
                        error = "下载到的不是可执行文件（MZ 头不对），可能拿到了 HTML 页面";
                        try { File.Delete(tmp); } catch { }
                        return false;
                    }
                }

                if (File.Exists(InstallerPath)) File.Delete(InstallerPath);
                File.Move(tmp, InstallerPath);
                Log.Write("Equalizer APO 安装包已下载: " + InstallerPath + "（" + (fi.Length / 1024 / 1024) + " MB）");
                return true;
            }
            catch (Exception ex)
            {
                error = "下载出错：" + ex.Message;
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                return false;
            }
        }

        /// <summary>
        /// 以管理员身份启动安装程序（会弹 UAC）。返回 null=已启动，否则错误说明。
        /// 安装向导里需要勾选要处理的输出设备（花再 / 耳机…）。
        /// </summary>
        public static string RunInstaller()
        {
            if (!InstallerReady) return "安装包不在了，请重新下载";
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(InstallerPath)
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                System.Diagnostics.Process.Start(psi);
                Log.Write("已启动 Equalizer APO 安装程序（UAC 提权）");
                return null;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) return "取消了管理员授权，安装没有进行";
                return "启动安装程序失败：" + ex.Message;
            }
            catch (Exception ex)
            {
                return "启动安装程序失败：" + ex.Message;
            }
        }
    }
}
