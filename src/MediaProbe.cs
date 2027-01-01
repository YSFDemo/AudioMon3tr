using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AudioMon3tr
{
    /// <summary>系统"正在播放"信息（全局媒体会话 SMTC）。</summary>
    internal sealed class NowPlaying
    {
        public string Title = "";
        public string Artist = "";
        public string Album = "";
        public string App = "";
        public long PositionMs;
        public long DurationMs;
        public string Status = "";
        public bool HasValue { get { return !string.IsNullOrEmpty(Title); } }
    }

    /// <summary>读取 Windows 全局媒体会话（任务栏歌词的地基）。</summary>
    internal static class MediaProbe
    {
        private static Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager _mgr;

        private static async Task<Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager> GetMgr()
        {
            if (_mgr == null)
                _mgr = await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            return _mgr;
        }

        /// <summary>
        /// 挑一个"像样的"媒体会话：优先正在播放、标题干净（不是 URL/index.html）、
        /// 且来源像播放器的。游戏启动器/浏览器下载页之类会被跳过。
        /// </summary>
        private static Windows.Media.Control.GlobalSystemMediaTransportControlsSession PickSession(
            Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager mgr)
        {
            var current = mgr.GetCurrentSession();
            var all = mgr.GetSessions();
            var list = new List<Windows.Media.Control.GlobalSystemMediaTransportControlsSession>();
            if (all != null) foreach (var x in all) list.Add(x);
            if (current != null && !list.Contains(current)) list.Insert(0, current);

            Windows.Media.Control.GlobalSystemMediaTransportControlsSession best = null;
            int bestScore = int.MinValue;
            foreach (var s2 in list)
            {
                if (s2 == null) continue;
                int score = 0;
                try
                {
                    var info = s2.GetPlaybackInfo();
                    if (info != null && info.PlaybackStatus ==
                        Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) score += 100;
                }
                catch { }
                string aumid = s2.SourceAppUserModelId ?? "";
                string low = aumid.ToLowerInvariant();
                foreach (string good in new[] { "spotify", "cloudmusic", "netease", "qqmusic", "foobar", "potplayer",
                                                "musicbee", "aimp", "vlc", "wmplayer", "zunemusic", "tidal",
                                                "kugou", "kuwo", "bilibili", "edge", "chrome", "firefox" })
                    if (low.Contains(good)) { score += 30; break; }
                if (s2 == current) score += 10;
                if (score > bestScore) { bestScore = score; best = s2; }
            }
            return best ?? current;
        }

        private static bool LooksLikeUrl(string t)
        {
            if (string.IsNullOrEmpty(t)) return false;
            string low = t.Trim().ToLowerInvariant();
            if (low.Length > 90) return true;
            return low.StartsWith("http") || low.Contains("index.html") || low.Contains("?lang=") ||
                   low.Contains("&amp;") || low.Contains(".html");
        }

        // ---- 播放控制（任务栏 widget 的按钮用）----
        public static async Task<bool> TryTogglePlayPauseAsync()
        {
            try { var m = await GetMgr(); var s = PickSession(m); return s != null && await s.TryTogglePlayPauseAsync(); }
            catch { return false; }
        }

        public static async Task<bool> TryNextAsync()
        {
            try { var m = await GetMgr(); var s = PickSession(m); return s != null && await s.TrySkipNextAsync(); }
            catch { return false; }
        }

        public static async Task<bool> TryPrevAsync()
        {
            try { var m = await GetMgr(); var s = PickSession(m); return s != null && await s.TrySkipPreviousAsync(); }
            catch { return false; }
        }

        /// <summary>取专辑封面（失败返回 null）。</summary>
        public static async Task<System.Drawing.Image> GetAlbumArtAsync()
        {
            try
            {
                var m = await GetMgr();
                var s = PickSession(m);
                if (s == null) return null;
                var props = await s.TryGetMediaPropertiesAsync();
                if (props == null || props.Thumbnail == null) return null;
                var ras = await props.Thumbnail.OpenReadAsync();
                if (ras == null || ras.Size == 0) return null;
                uint size = (uint)ras.Size;
                var buffer = new Windows.Storage.Streams.Buffer(size);
                await ras.ReadAsync(buffer, size, Windows.Storage.Streams.InputStreamOptions.None);
                var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer);
                byte[] bytes = new byte[size];
                reader.ReadBytes(bytes);
                using (var ms = new System.IO.MemoryStream(bytes))
                    return new System.Drawing.Bitmap(ms);
            }
            catch { return null; }
        }

        public static async Task<NowPlaying> GetNowPlayingAsync()
        {
            var np = new NowPlaying();
            try
            {
                var mgr = await GetMgr();
                var ses = PickSession(mgr);
                if (ses == null) { np.Status = "无会话"; return np; }
                var props = await ses.TryGetMediaPropertiesAsync();
                if (props != null)
                {
                    np.Title = props.Title ?? "";
                    np.Artist = props.Artist ?? "";
                    np.Album = props.AlbumTitle ?? "";
                }
                np.App = ses.SourceAppUserModelId ?? "";
                var tl = ses.GetTimelineProperties();
                if (tl != null)
                {
                    np.PositionMs = (long)tl.Position.TotalMilliseconds;
                    np.DurationMs = (long)(tl.EndTime - tl.StartTime).TotalMilliseconds;
                }
                var info = ses.GetPlaybackInfo();
                np.Status = info != null ? info.PlaybackStatus.ToString() : "";

                // 标题像 URL / index.html 的（游戏启动器之类）不算音乐
                if (LooksLikeUrl(np.Title) || LooksLikeUrl(np.Artist))
                {
                    np.Title = ""; np.Artist = ""; np.Album = "";
                    np.Status = "已忽略(非音乐)";
                }
            }
            catch (Exception ex) { np.Status = "异常:" + ex.GetType().Name; }
            return np;
        }
    }
}
