using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace AudioMon3tr
{
    /// <summary>
    /// 花再 Halo PixelBar 的天气来源（2026-11-24 新增）。
    ///
    /// 为什么不用 EDIFIER 自己的云接口：逆向确认 `/edifier_connect_hd/api/v1/city-weather` 除了
    /// 签名还要真实登录态/设备上下文，直连永远返回 {"code":400,"message":"非法请求"}。
    /// 所以按逆向报告 §7.4 的做法改用 **open-meteo**（免费、免密钥）取温度与 WMO 天气码，
    /// 再在本地拼成和 App 完全一致的文本：`气温23℃，晴`。
    ///
    /// 定位三种方式（对应配置 @pixelLocMode）：
    ///   city   = 从内置常用城市表选（带坐标，**不需要联网查城市**，最稳）；表里没有的再走 geocoding 接口
    ///   ip     = 调 ipapi.co / ip-api.com 按出口 IP 定位（若本机走代理/VPN 会落到国外，故仅作可选）
    ///   custom = 完全手写文本，不联网（@pixelText）
    ///
    /// 本类所有方法都是同步阻塞的，**只能在后台线程调用**（UI 线程一律 Task.Run）。
    /// </summary>
    public class PixelBarWeatherResult
    {
        public bool Ok;
        public string Text = "";       // 最终要发给音响的文本
        public string Where = "";      // 城市/来源说明（写日志用）
        public string Error = "";      // 失败原因（中文）
    }

    public static class PixelBarWeather
    {
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            try { c.DefaultRequestHeaders.UserAgent.ParseAdd("AudioMon3tr/1.0"); } catch { }
            return c;
        }

        // ---------------------------------------------------------------- 城市表
        /// <summary>
        /// 内置常用城市（名称 → 纬度/经度）。坐标写死就不用先调 geocoding 接口，
        /// 断网/代理环境下也能立刻算出坐标；用户选这些城市时天气接口只走一次。
        /// 需要更多城市时直接往下加，格式： {"城市名", 纬度, 经度}。
        /// </summary>
        private static readonly (string Name, double Lat, double Lon)[] Cities =
        {
            ("北京", 39.9042, 116.4074), ("上海", 31.2304, 121.4737), ("广州", 23.1291, 113.2644),
            ("深圳", 22.5431, 114.0579), ("天津", 39.3434, 117.3616), ("重庆", 29.5630, 106.5516),
            ("杭州", 30.2741, 120.1551), ("南京", 32.0603, 118.7969), ("武汉", 30.5928, 114.3055),
            ("成都", 30.5728, 104.0668), ("西安", 34.3416, 108.9398), ("苏州", 31.2989, 120.5853),
            ("长沙", 28.2282, 112.9388), ("沈阳", 41.8057, 123.4315), ("青岛", 36.0671, 120.3826),
            ("郑州", 34.7466, 113.6254), ("大连", 38.9140, 121.6147), ("东莞", 23.0207, 113.7518),
            ("宁波", 29.8683, 121.5440), ("厦门", 24.4798, 118.0894), ("福州", 26.0745, 119.2965),
            ("无锡", 31.4912, 120.3119), ("合肥", 31.8206, 117.2272), ("昆明", 25.0389, 102.7183),
            ("哈尔滨", 45.8038, 126.5349), ("济南", 36.6512, 117.1201), ("佛山", 23.0219, 113.1214),
            ("长春", 43.8171, 125.3235), ("石家庄", 38.0428, 114.5149), ("南宁", 22.8170, 108.3665),
            ("贵阳", 26.6477, 106.6302), ("太原", 37.8706, 112.5489), ("南昌", 28.6820, 115.8579),
            ("温州", 27.9938, 120.6994), ("桂林", 25.2344, 110.1799), ("海口", 20.0444, 110.1999),
            ("兰州", 36.0611, 103.8343), ("乌鲁木齐", 43.8256, 87.6168), ("呼和浩特", 40.8424, 111.7490),
            ("银川", 38.4872, 106.2309), ("西宁", 36.6171, 101.7782), ("拉萨", 29.6520, 91.1721),
            ("三亚", 18.2528, 109.5119), ("珠海", 22.2707, 113.5767), ("中山", 22.5176, 113.3926),
            ("惠州", 23.1115, 114.4152), ("汕头", 23.3541, 116.6820), ("金华", 29.0784, 119.6474),
            ("嘉兴", 30.7461, 120.7555), ("台州", 28.6562, 121.4208), ("扬州", 32.3942, 119.4129),
            ("徐州", 34.2058, 117.2841), ("常州", 31.8112, 119.9740), ("南通", 31.9802, 120.8943),
            ("烟台", 37.4638, 121.4479), ("潍坊", 36.7069, 119.1618), ("威海", 37.5128, 122.1204),
            ("洛阳", 34.6197, 112.4540), ("开封", 34.7972, 114.3076), ("保定", 38.8671, 115.4845),
            ("唐山", 39.6309, 118.1805), ("襄阳", 32.0090, 112.1220), ("宜昌", 30.6919, 111.2865),
            ("株洲", 27.8274, 113.1517), ("衡阳", 26.8934, 112.5720), ("赣州", 25.8309, 114.9350),
            ("九江", 29.7050, 116.0019), ("泉州", 24.8741, 118.6757), ("莆田", 25.4541, 119.0078),
            ("湛江", 21.2707, 110.3594), ("北海", 21.4811, 109.1202), ("秦皇岛", 39.9354, 119.6005),
            ("张家口", 40.8118, 114.8876), ("大同", 40.0768, 113.3001), ("包头", 40.6576, 109.8403),
            ("鄂尔多斯", 39.6086, 109.7813), ("嘉峪关", 39.7729, 98.2891), ("克拉玛依", 45.5809, 84.8892),
            ("大理", 25.6065, 100.2676), ("丽江", 26.8721, 100.2299), ("香港", 22.3193, 114.1694),
            ("澳门", 22.1987, 113.5439), ("台北", 25.0330, 121.5654),
        };

        /// <summary>内置城市名列表（给 UI 的城市下拉用）。</summary>
        public static string[] CityNames()
        {
            var list = new List<string>(Cities.Length);
            foreach (var c in Cities) list.Add(c.Name);
            return list.ToArray();
        }

        /// <summary>在内置表里查坐标（命中返回 true）。</summary>
        public static bool TryCityInTable(string name, out double lat, out double lon)
        {
            lat = lon = 0;
            string want = (name ?? "").Trim();
            if (want.Length == 0) return false;
            foreach (var c in Cities)
            {
                if (string.Equals(c.Name, want, StringComparison.OrdinalIgnoreCase))
                {
                    lat = c.Lat; lon = c.Lon; return true;
                }
            }
            return false;
        }

        // ---------------------------------------------------------------- 对外入口
        /// <summary>
        /// 按设置取一次天气文本。city 模式优先查内置表，查不到再走 geocoding；
        /// ip 模式按出口 IP；custom 模式直接返回 @pixelText。**必须后台线程调用。**
        /// </summary>
        public static PixelBarWeatherResult Fetch(AppSettings st)
        {
            string mode = Config.NormalizeLocMode(st.PixelLocMode);
            if (mode == "custom")
            {
                string t = (st.PixelText ?? "").Trim();
                if (t.Length == 0) return Fail("手写文本是空的（@pixelText），请在这个页面填一句，例如：气温23℃，晴");
                return Ok(t, "手写文本");
            }

            if (mode == "ip")
            {
                var r = FetchByIp();
                if (r.Ok) return r;
                // IP 定位失败时退回城市，别让屏上一直空着
                string city = (st.PixelCity ?? "").Trim();
                if (city.Length > 0)
                {
                    var r2 = FetchByCity(city);
                    if (r2.Ok) { r2.Where += "（IP 定位失败，回退城市）"; return r2; }
                    return Fail("IP 定位失败，回退城市也失败：" + r.Error + " / " + r2.Error);
                }
                return r;
            }

            // city
            string want = (st.PixelCity ?? "").Trim();
            if (want.Length == 0) return Fail("还没选城市（@pixelCity 为空）");
            return FetchByCity(want);
        }

        /// <summary>按城市名取天气：先内置表，再 geocoding。</summary>
        public static PixelBarWeatherResult FetchByCity(string city)
        {
            if (TryCityInTable(city, out double lat, out double lon))
                return FetchByCoords(lat, lon, city.Trim());

            string err;
            if (!Geocode(city, out lat, out lon, out string realName, out err))
                return Fail("找不到城市「" + city + "」：" + err);
            return FetchByCoords(lat, lon, realName);
        }

        /// <summary>按 IP 定位取天气（ipapi.co 优先，ip-api.com 兜底）。</summary>
        public static PixelBarWeatherResult FetchByIp()
        {
            var loc = LocateByIp();
            if (!loc.Ok) return Fail(loc.Error);
            var r = FetchByCoords(loc.Lat, loc.Lon, loc.Where);
            if (r.Ok) r.Where = "IP定位·" + r.Where;
            return r;
        }

        /// <summary>按坐标取实时天气并拼成设备文本。</summary>
        public static PixelBarWeatherResult FetchByCoords(double lat, double lon, string where)
        {
            try
            {
                string url = string.Format(CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0:F4}&longitude={1:F4}" +
                    "&current=temperature_2m,weather_code&timezone=Asia%2FShanghai", lat, lon);
                string json = Http.GetStringAsync(url).GetAwaiter().GetResult();
                using (var doc = JsonDocument.Parse(json))
                {
                    JsonElement root = doc.RootElement;
                    if (!root.TryGetProperty("current", out JsonElement cur))
                        return Fail("天气接口没有 current 字段");
                    if (!cur.TryGetProperty("temperature_2m", out JsonElement temEl) || temEl.ValueKind != JsonValueKind.Number)
                        return Fail("天气接口没有温度数据");
                    double tem = temEl.GetDouble();
                    int code = -1;
                    if (cur.TryGetProperty("weather_code", out JsonElement codeEl) && codeEl.ValueKind == JsonValueKind.Number)
                        code = codeEl.GetInt32();
                    string wea = WmoToChinese(code);
                    string text = "气温" + Math.Round(tem).ToString(CultureInfo.InvariantCulture) + "℃，" + wea;
                    var r = Ok(text, where);
                    r.Where += string.Format(CultureInfo.InvariantCulture, " ({0:F1}℃/{1})", tem, code);
                    return r;
                }
            }
            catch (Exception ex)
            {
                return Fail("天气接口失败：" + ex.Message);
            }
        }

        // ---------------------------------------------------------------- 定位
        public class IpLocation
        {
            public bool Ok;
            public double Lat, Lon;
            public string Where = "";
            public string Error = "";
        }

        /// <summary>按出口 IP 定位（两个免费接口都试一遍）。失败多半是本机走了代理/VPN。</summary>
        public static IpLocation LocateByIp()
        {
            // 1) ipapi.co
            try
            {
                string json = Http.GetStringAsync("https://ipapi.co/json/").GetAwaiter().GetResult();
                using (var doc = JsonDocument.Parse(json))
                {
                    JsonElement r = doc.RootElement;
                    if (r.TryGetProperty("latitude", out JsonElement la) && la.ValueKind == JsonValueKind.Number &&
                        r.TryGetProperty("longitude", out JsonElement lo) && lo.ValueKind == JsonValueKind.Number)
                    {
                        string city = r.TryGetProperty("city", out JsonElement c0) && c0.ValueKind == JsonValueKind.String ? c0.GetString() : "";
                        return new IpLocation { Ok = true, Lat = la.GetDouble(), Lon = lo.GetDouble(), Where = string.IsNullOrEmpty(city) ? "IP定位" : city };
                    }
                }
            }
            catch { /* 换下一个 */ }

            // 2) ip-api.com（必须 http，免费版不支持 https）
            try
            {
                string json = Http.GetStringAsync("http://ip-api.com/json/?lang=zh-CN").GetAwaiter().GetResult();
                using (var doc = JsonDocument.Parse(json))
                {
                    JsonElement r = doc.RootElement;
                    if (r.TryGetProperty("status", out JsonElement s) && s.ValueKind == JsonValueKind.String &&
                        string.Equals(s.GetString(), "success", StringComparison.OrdinalIgnoreCase) &&
                        r.TryGetProperty("lat", out JsonElement la) && la.ValueKind == JsonValueKind.Number &&
                        r.TryGetProperty("lon", out JsonElement lo) && lo.ValueKind == JsonValueKind.Number)
                    {
                        string city = r.TryGetProperty("city", out JsonElement c0) && c0.ValueKind == JsonValueKind.String ? c0.GetString() : "";
                        return new IpLocation { Ok = true, Lat = la.GetDouble(), Lon = lo.GetDouble(), Where = string.IsNullOrEmpty(city) ? "IP定位" : city };
                    }
                }
            }
            catch { }

            return new IpLocation
            {
                Error = "IP 定位失败（本机可能走了代理/VPN）。建议改成「从城市列表选」，一次选好就不用再管。"
            };
        }

        /// <summary>用 open-meteo 的 geocoding 把城市名换成坐标（内置表没有的城市才需要）。</summary>
        public static bool Geocode(string city, out double lat, out double lon, out string realName, out string err)
        {
            lat = lon = 0; realName = city ?? ""; err = "";
            try
            {
                string url = "https://geocoding-api.open-meteo.com/v1/search?name=" +
                             Uri.EscapeDataString(city ?? "") + "&count=1&language=zh&format=json";
                string json = Http.GetStringAsync(url).GetAwaiter().GetResult();
                using (var doc = JsonDocument.Parse(json))
                {
                    if (!doc.RootElement.TryGetProperty("results", out JsonElement arr) ||
                        arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
                    {
                        err = "geocoding 没有结果";
                        return false;
                    }
                    JsonElement r0 = arr[0];
                    if (!r0.TryGetProperty("latitude", out JsonElement la) || !r0.TryGetProperty("longitude", out JsonElement lo))
                    {
                        err = "geocoding 结果缺坐标";
                        return false;
                    }
                    lat = la.GetDouble(); lon = lo.GetDouble();
                    if (r0.TryGetProperty("name", out JsonElement nm) && nm.ValueKind == JsonValueKind.String)
                        realName = nm.GetString() ?? realName;
                    return true;
                }
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return false;
            }
        }

        // ---------------------------------------------------------------- WMO 码
        /// <summary>WMO weather_code → 中文（与 App 文案风格一致，取简短说法）。</summary>
        public static string WmoToChinese(int code)
        {
            switch (code)
            {
                case 0: return "晴";
                case 1: return "晴间多云";
                case 2: return "多云";
                case 3: return "阴";
                case 45: return "雾";
                case 48: return "雾凇";
                case 51: return "小毛毛雨";
                case 53: return "毛毛雨";
                case 55: return "大毛毛雨";
                case 56: return "冻毛毛雨";
                case 57: return "强冻毛毛雨";
                case 61: return "小雨";
                case 63: return "中雨";
                case 65: return "大雨";
                case 66: return "冻雨";
                case 67: return "强冻雨";
                case 71: return "小雪";
                case 73: return "中雪";
                case 75: return "大雪";
                case 77: return "米雪";
                case 80: return "小阵雨";
                case 81: return "阵雨";
                case 82: return "强阵雨";
                case 85: return "小阵雪";
                case 86: return "大阵雪";
                case 95: return "雷阵雨";
                case 96: return "雷阵雨伴冰雹";
                case 99: return "强雷阵雨伴冰雹";
                default: return code < 0 ? "未知天气" : "天气码" + code;
            }
        }

        // ---------------------------------------------------------------- 小工具
        private static PixelBarWeatherResult Ok(string text, string where)
        {
            return new PixelBarWeatherResult { Ok = true, Text = text, Where = where };
        }

        private static PixelBarWeatherResult Fail(string err)
        {
            return new PixelBarWeatherResult { Ok = false, Error = err };
        }

        /// <summary>把文本截到设备能显示的长度（按 UTF-8 字节，超长从尾部丢字符）。</summary>
        public static string TruncateUtf8(string text, int maxChars, int maxBytes)
        {
            if (text == null) return "";
            if (maxChars > 0 && text.Length > maxChars) text = text.Substring(0, maxChars);
            while (Encoding.UTF8.GetByteCount(text) > maxBytes && text.Length > 0)
                text = text.Substring(0, text.Length - 1);
            return text;
        }
    }
}
