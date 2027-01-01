using System;
using System.IO;

namespace AudioMon3tr
{
    /// <summary>
    /// 改名（HotkeysPro → AudioMon3tr）之后的一次性迁移：
    /// 把老版本的数据目录/配置搬过来，别让用户丢设置。
    ///   %APPDATA%\HotkeysPro          → %APPDATA%\AudioMon3tr      （tuning.txt、lyrics\）
    ///   C:\ProgramData\HotkeysPro     → C:\ProgramData\AudioMon3tr （fxdsp-params.txt）
    ///   程序目录\hotkeyspro.txt        → 程序目录\audiomon3tr.txt    （在 MainForm 里处理）
    /// 只在"新目录不存在、老目录存在"时做一次，之后不再动。
    /// </summary>
    internal static class Migration
    {
        public static void RunOnce()
        {
            try
            {
                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                CopyDirIfMissing(Path.Combine(roaming, "HotkeysPro"), Path.Combine(roaming, "AudioMon3tr"));

                string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                CopyDirIfMissing(Path.Combine(common, "HotkeysPro"), Path.Combine(common, "AudioMon3tr"));
            }
            catch (Exception ex) { Log.Write("迁移老数据失败: " + ex.Message); }
        }

        /// <summary>配置文件和 exe 同目录：老的 hotkeyspro.txt 复制成 audiomon3tr.txt。</summary>
        public static void MigrateConfigFile(string appDir)
        {
            try
            {
                string newCfg = Path.Combine(appDir, "audiomon3tr.txt");
                if (File.Exists(newCfg)) return;

                // 老配置可能在：同目录 hotkeyspro.txt；或者上一级的老安装目录 HotkeysPro
                string[] candidates = {
                    Path.Combine(appDir, "hotkeyspro.txt"),
                    Path.GetFullPath(Path.Combine(appDir, "..", "HotkeysPro", "hotkeyspro.txt")),
                    Path.GetFullPath(Path.Combine(appDir, "..", "..", "HotkeysPro", "hotkeyspro.txt"))
                };
                foreach (string oldCfg in candidates)
                {
                    if (!File.Exists(oldCfg)) continue;
                    File.Copy(oldCfg, newCfg, false);
                    Log.Write("已迁移配置：" + oldCfg + " → " + newCfg);
                    return;
                }
            }
            catch (Exception ex) { Log.Write("迁移配置文件失败: " + ex.Message); }
        }

        private static void CopyDirIfMissing(string oldDir, string newDir)
        {
            try
            {
                if (!Directory.Exists(oldDir) || Directory.Exists(newDir)) return;
                Directory.CreateDirectory(newDir);
                foreach (string f in Directory.GetFiles(oldDir, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(oldDir.Length).TrimStart('\\', '/');
                    string dst = Path.Combine(newDir, rel);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.Copy(f, dst, false);
                    }
                    catch { }
                }
                Log.Write("已迁移目录: " + oldDir + " → " + newDir);
            }
            catch (Exception ex) { Log.Write("迁移目录失败(" + oldDir + "): " + ex.Message); }
        }
    }
}
