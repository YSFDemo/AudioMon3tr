using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AudioMon3tr
{
    public class DetectedGame
    {
        public string Name = "";
        public string Exe = "";
        public string Source = "";      // Steam / Epic / 手动
        public override string ToString() { return Name + "    [" + Source + "]"; }
    }

    /// <summary>扫本机装了哪些游戏（Steam / Epic / 手动指定的 exe）。</summary>
    public static class GameScanner
    {
        private static readonly string[] ExeBlacklist =
        {
            "unins", "setup", "install", "vcredist", "vc_redist", "dxsetup", "dxwebsetup", "redist",
            "crash", "crashhandler", "unitycrashhandler", "battleye", "easyanticheat", "anticheat",
            "dotnet", "7za", "7z.exe", "ffmpeg", "cefprocess", "python", "node", "steamerrorreporter",
            "notification_helper", "renderdoc", "dxdiag", "oalinst", "physx", "xinput", "gfwlive",
            "nullrenderer", "dedicated_server", "busybox", "downloader", "crashreport", "crashreporter"
        };

        // 几个路径比较特别的游戏，直接给准确答案
        private static readonly Dictionary<string, string> KnownExe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "counter-strike global offensive", @"game\bin\win64\cs2.exe" },
            { "counter-strike 2", @"game\bin\win64\cs2.exe" },
            { "hearts of iron iv", "hoi4.exe" },
            { "don't starve together", @"bin\dontstarve_steam.exe" },
            { "tmodloader", "tModLoader.exe" },
            { "live2dviewerex", "Live2DViewerEX.exe" },
            { "unturned", "Unturned.exe" },
            { "titanfall2", "Titanfall2.exe" },
            { "dont starve together", @"bin\dontstarve_steam.exe" }
        };

        public static List<DetectedGame> ScanAll()
        {
            var list = new List<DetectedGame>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { ScanSteam(list, seen); } catch (Exception ex) { Log.Write("扫描 Steam 失败: " + ex.Message); }
            try { ScanEpic(list, seen); } catch (Exception ex) { Log.Write("扫描 Epic 失败: " + ex.Message); }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            Log.Write("扫描到 " + list.Count + " 个游戏");
            return list;
        }

        // ---------------- Steam ----------------
        public static string SteamPath()
        {
            foreach (string key in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam" })
            {
                try
                {
                    string v = Registry.GetValue(key, "SteamPath", null) as string;
                    if (string.IsNullOrEmpty(v)) v = Registry.GetValue(key, "InstallPath", null) as string;
                    if (!string.IsNullOrEmpty(v) && Directory.Exists(v)) return v.Replace('/', '\\');
                }
                catch { }
            }
            return "";
        }

        private static void ScanSteam(List<DetectedGame> list, HashSet<string> seen)
        {
            string steam = SteamPath();
            if (string.IsNullOrEmpty(steam)) return;

            var libs = new List<string> { steam };
            string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                try
                {
                    string text = File.ReadAllText(vdf);
                    foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string p = m.Groups[1].Value.Replace(@"\\", @"\");
                        if (Directory.Exists(p) && !libs.Exists(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                            libs.Add(p);
                    }
                }
                catch (Exception ex) { Log.Write("解析 libraryfolders.vdf 失败: " + ex.Message); }
            }

            foreach (string lib in libs)
            {
                string appsDir = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(appsDir)) continue;
                string[] acfs;
                try { acfs = Directory.GetFiles(appsDir, "appmanifest_*.acf"); } catch { continue; }
                foreach (string acf in acfs)
                {
                    string name = "", installdir = "";
                    try
                    {
                        string t = File.ReadAllText(acf);
                        var mn = Regex.Match(t, "\"name\"\\s+\"([^\"]*)\"");
                        var md = Regex.Match(t, "\"installdir\"\\s+\"([^\"]*)\"");
                        if (mn.Success) name = mn.Groups[1].Value;
                        if (md.Success) installdir = md.Groups[1].Value;
                    }
                    catch { continue; }
                    if (name.Length == 0 || installdir.Length == 0) continue;

                    string dir = Path.Combine(appsDir, "common", installdir);
                    if (!Directory.Exists(dir)) continue;
                    // 工具类不算游戏
                    if (Regex.IsMatch(name, @"^(Steamworks |Proton|Steam Linux|SteamVR)", RegexOptions.IgnoreCase)) continue;

                    string exe = FindMainExe(dir, name, installdir);
                    if (string.IsNullOrEmpty(exe)) continue;
                    if (!seen.Add(exe)) continue;
                    list.Add(new DetectedGame { Name = CleanName(name), Exe = exe, Source = "Steam" });
                }
            }
        }

        // ---------------- Epic ----------------
        private static void ScanEpic(List<DetectedGame> list, HashSet<string> seen)
        {
            string manifests = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(manifests)) return;

            foreach (string f in Directory.GetFiles(manifests, "*.item"))
            {
                try
                {
                    string t = File.ReadAllText(f);
                    string name = MatchJson(t, "DisplayName");
                    string loc = MatchJson(t, "InstallLocation");
                    string exeRel = MatchJson(t, "LaunchExecutable");
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(loc)) continue;
                    string exe = "";
                    if (!string.IsNullOrEmpty(exeRel))
                    {
                        string p = Path.Combine(loc.Replace('/', '\\'), exeRel.Replace('/', '\\'));
                        if (File.Exists(p)) exe = p;
                    }
                    if (string.IsNullOrEmpty(exe)) exe = FindMainExe(loc, name, Path.GetFileName(loc));
                    if (string.IsNullOrEmpty(exe)) continue;
                    if (!seen.Add(exe)) continue;
                    list.Add(new DetectedGame { Name = CleanName(name), Exe = exe, Source = "Epic" });
                }
                catch { }
            }
        }

        private static string MatchJson(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            return Regex.Unescape(m.Groups[1].Value).Replace("\\\\", "\\");
        }

        // ---------------- 找主程序 ----------------
        public static string FindMainExe(string dir, string gameName, string installDir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "";

            // 1) 特例表
            string hit;
            if (KnownExe.TryGetValue(installDir ?? "", out hit) || KnownExe.TryGetValue(gameName ?? "", out hit))
            {
                string p = Path.Combine(dir, hit);
                if (File.Exists(p)) return p;
            }

            // 2) 通用启发式：名字像 > 体积大 > 层级浅
            var tokens = Tokens(gameName + " " + (installDir ?? ""));
            string best = "";
            double bestScore = 0;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories); }
            catch { return ""; }

            int guard = 0;
            foreach (string f in files)
            {
                if (++guard > 4000) break;
                string lower = f.ToLowerInvariant();
                string file = Path.GetFileName(lower);
                bool bad = false;
                foreach (string b in ExeBlacklist) if (file.Contains(b)) { bad = true; break; }
                if (bad) continue;
                string rel = lower.Substring(dir.Length).TrimStart('\\');
                if (rel.StartsWith("redist") || rel.Contains("\\redist\\") || rel.Contains("\\support\\") || rel.Contains("\\tools\\")) continue;
                int depth = rel.Split('\\').Length;

                double score = 0;
                foreach (string t in tokens)
                    if (file.Contains(t)) { score += 60; break; }
                try { score += Math.Min(40, Math.Log10(Math.Max(1, new FileInfo(f).Length)) * 6); } catch { }
                score -= depth * 6;
                if (score > bestScore) { bestScore = score; best = f; }
            }
            return bestScore > 20 ? best : "";
        }

        private static List<string> Tokens(string s)
        {
            var res = new List<string>();
            foreach (string t in Regex.Split((s ?? "").ToLowerInvariant(), "[^a-z0-9]+"))
                if (t.Length >= 3 && !res.Contains(t)) res.Add(t);
            return res;
        }

        private static string CleanName(string n)
        {
            if (string.IsNullOrEmpty(n)) return "";
            return n.Replace("&#39;", "'").Replace("&amp;", "&").Trim();
        }
    }
}
