using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AudioMon3tr
{
    /// <summary>一行歌词。</summary>
    internal sealed class LyricLine
    {
        public long TimeMs;
        public string Text = "";
    }

    /// <summary>
    /// 歌词获取与缓存：按「歌名 - 歌手」去网易云搜一次，拿 LRC 解析成时间轴。
    /// 拿不到就返回空列表，悬浮条只显示歌名/歌手（不影响主流程）。
    /// </summary>
    internal static class LyricStore
    {
        private static readonly HttpClient Http = CreateClient();
        private static readonly Dictionary<string, List<LyricLine>> Cache = new Dictionary<string, List<LyricLine>>();
        private static readonly object Lock = new object();
        public static string LastError = "";

        private static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120 Safari/537.36");
            c.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://music.163.com/");
            return c;
        }

        private static string CacheDir()
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                    "AudioMon3tr", "lyrics");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }

        private static string KeyOf(string title, string artist)
        {
            return (title + "\u0001" + artist).ToLowerInvariant();
        }

        private static string FileOf(string key)
        {
            // 用简单的哈希做文件名，避免非法字符
            uint h = 2166136261;
            foreach (char ch in key) { h ^= ch; h *= 16777619; }
            return Path.Combine(CacheDir(), h.ToString("X8") + ".lrc");
        }

        /// <summary>取歌词（内存 → 磁盘缓存 → 网络）。</summary>
        public static async Task<List<LyricLine>> GetAsync(string title, string artist)
        {
            return await GetAsync(title, artist, 0);
        }

        public static async Task<List<LyricLine>> GetAsync(string title, string artist, long durationMs)
        {
            if (string.IsNullOrWhiteSpace(title)) return new List<LyricLine>();
            string key = KeyOf(title, artist);
            lock (Lock)
                if (Cache.TryGetValue(key, out var hit)) return hit;

            // 磁盘缓存
            try
            {
                string f = FileOf(key);
                if (File.Exists(f))
                {
                    var parsed = Parse(File.ReadAllText(f, Encoding.UTF8));
                    lock (Lock) Cache[key] = parsed;
                    return parsed;
                }
            }
            catch { }

            // 网络
            List<LyricLine> result = new List<LyricLine>();
            LastError = "";
            try
            {
                string lrc = await FetchLrcAsync(title, artist, durationMs);
                if (string.IsNullOrEmpty(lrc)) LastError = "接口没返回歌词";
                if (!string.IsNullOrEmpty(lrc))
                {
                    result = Parse(lrc);
                    try { File.WriteAllText(FileOf(key), lrc, new UTF8Encoding(false)); } catch { }
                }
            }
            catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; }
            lock (Lock) Cache[key] = result;
            return result;
        }

        private static async Task<string> FetchLrcAsync(string title, string artist, long durationMs)
        {
            string q = string.IsNullOrWhiteSpace(artist) ? title : (title + " " + artist);
            string searchUrl = "https://music.163.com/api/search/get/web?s=" + Uri.EscapeDataString(q) + "&type=1&limit=3";
            string body = await Http.GetStringAsync(searchUrl);
            using (var doc = JsonDocument.Parse(body))
            {
                if (!doc.RootElement.TryGetProperty("result", out var res)) return null;
                if (!res.TryGetProperty("songs", out var songs) || songs.GetArrayLength() == 0) { LastError = "搜索结果为空"; return null; }

                // 按匹配度排好序，逐个试（有的歌没歌词/没版权）
                string wantTitle = (title ?? "").Trim();
                string wantArtist = (artist ?? "").Trim();
                var ranked = new List<KeyValuePair<int, long>>();
                int n = Math.Min(6, songs.GetArrayLength());
                for (int i = 0; i < n; i++)
                {
                    var sg = songs[i];
                    string sn = sg.TryGetProperty("name", out var pn) ? (pn.GetString() ?? "") : "";
                    string sa = "";
                    try
                    {
                        if (sg.TryGetProperty("artists", out var arts) && arts.GetArrayLength() > 0 &&
                            arts[0].TryGetProperty("name", out var an))
                            sa = an.GetString() ?? "";
                    }
                    catch { }
                    int score = 0;
                    if (sn.Length > 0 && wantTitle.Length > 0)
                    {
                        if (string.Equals(sn, wantTitle, StringComparison.OrdinalIgnoreCase)) score += 100;
                        else if (sn.IndexOf(wantTitle, StringComparison.OrdinalIgnoreCase) >= 0) score += 60;
                        else if (wantTitle.IndexOf(sn, StringComparison.OrdinalIgnoreCase) >= 0) score += 40;
                        else score -= 20;          // 名字都不沾边，往后排
                    }
                    if (sa.Length > 0 && wantArtist.Length > 0 &&
                        sa.IndexOf(wantArtist, StringComparison.OrdinalIgnoreCase) >= 0) score += 50;
                    // 时长最靠谱：和正在播放的时长相差 3 秒内直接大力加分
                    try
                    {
                        if (durationMs > 10000 && sg.TryGetProperty("duration", out var pd))
                        {
                            long dur = pd.GetInt64();
                            long diff = Math.Abs(dur - durationMs);
                            if (diff < 3000) score += 200;
                            else if (diff < 10000) score += 60;
                        }
                    }
                    catch { }
                    score -= i;
                    ranked.Add(new KeyValuePair<int, long>(score, sg.GetProperty("id").GetInt64()));
                }
                if (ranked.Count == 0) { LastError = "没有候选歌曲"; return null; }
                ranked.Sort((a, b) => b.Key.CompareTo(a.Key));

                foreach (var pair in ranked)
                {
                    // 歌名/歌手都对不上的候选直接跳过（否则会抓到翻唱、串烧）
                    if (pair.Key <= 0) continue;
                    long id = pair.Value;
                    string lyricUrl = "https://music.163.com/api/song/lyric?id=" + id + "&lv=1&kv=1&tv=-1";
                    string lb = await Http.GetStringAsync(lyricUrl);
                    using (var ld = JsonDocument.Parse(lb))
                    {
                        if (ld.RootElement.TryGetProperty("lrc", out var lrc) &&
                            lrc.TryGetProperty("lyric", out var text))
                        {
                            string got = text.GetString();
                            if (!string.IsNullOrWhiteSpace(got)) return got;
                        }
                    }
                }
            }
            return null;
        }

        /// <summary>解析 LRC 文本 → 时间轴（支持 [mm:ss.xx] 与一行多时间标签）。</summary>
        public static List<LyricLine> Parse(string lrc)
        {
            var list = new List<LyricLine>();
            if (string.IsNullOrEmpty(lrc)) return list;
            var tag = new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]");
            foreach (string raw in lrc.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                var ms = tag.Matches(line);
                if (ms.Count == 0) continue;
                string text = tag.Replace(line, "").Trim();
                foreach (Match m in ms)
                {
                    int min = int.Parse(m.Groups[1].Value);
                    int sec = int.Parse(m.Groups[2].Value);
                    int frac = 0;
                    if (m.Groups[3].Success)
                    {
                        string f = m.Groups[3].Value;
                        if (f.Length == 3) frac = int.Parse(f);
                        else if (f.Length == 2) frac = int.Parse(f) * 10;
                        else frac = int.Parse(f) * 100;
                    }
                    list.Add(new LyricLine { TimeMs = min * 60000L + sec * 1000L + frac, Text = text });
                }
            }
            list.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
            return list;
        }

        /// <summary>按播放位置取当前该显示的那一行（返回下标，找不到返回 -1）。</summary>
        public static int IndexAt(List<LyricLine> lines, long posMs)
        {
            if (lines == null || lines.Count == 0) return -1;
            int idx = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].TimeMs <= posMs) idx = i;
                else break;
            }
            return idx;
        }
    }
}
