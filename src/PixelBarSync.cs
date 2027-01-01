using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace AudioMon3tr
{
    /// <summary>设备能力（CM_65 的基础信息 + CM_D8 的功能位）。</summary>
    internal class PixelBarCaps
    {
        public bool Ok;
        public string Error = "";
        public byte EncType;          // 0x00 明文（PixelBar 实测）/ 0x10 / 0x30 / 0x31
        public int MaxSend = 64;
        public string Variant = "";   // 时间校准变体：b20 / b21 / b26
        public uint[] XteaKey;        // 只有 0x31 机型需要
        public string ProtoLine = ""; // 日志用
    }

    /// <summary>
    /// 花再 Halo PixelBar 屏的「时间 + 天气」同步调度（2026-11-24 起原生 HID 直连，
    /// 不再依赖 EDIFIER TempoHub —— 老的「静默拉起 + 定时重启 TempoHub」机制已删除）。
    ///
    /// 线程契约（重要）：
    ///   · 本类所有 IO 都是同步阻塞的，**只能在后台线程跑**；
    ///   · 定时器用 System.Threading.Timer（线程池），绝不占用 UI 线程消息循环；
    ///   · UI 触发同步一律 Task.Run(() => PixelBarSync.SyncNow(...))。
    /// </summary>
    internal static class PixelBarSync
    {
        private const byte CmdBaseInfo = 0x65;
        private const byte CmdFeature = 0xD8;
        private const byte CmdTime = 0x77;
        private const byte CmdTextQuery = 0xE7;
        private const byte CmdTextSet = 0xE8;
        private const byte WeatherSourceId = 13;   // App 里天气用的文本通道号

        private static readonly object Gate = new object();
        private static AppSettings _st;
        private static Timer _timer;       // 周期巡检
        private static Timer _bootTimer;   // 启动后的一次性同步
        /// <summary>是否正在同步（UI 可据此禁用按钮/显示"正在同步"）。</summary>
        public static volatile bool Busy;
        private static DateTime _lastTimeSync = DateTime.MinValue;
        private static DateTime _lastWeatherSync = DateTime.MinValue;

        /// <summary>最近一次同步的结果摘要（给 UI/日志看）。</summary>
        public static volatile string LastStatus = "还没同步过";
        /// <summary>最近一次探测到的设备信息（产品名/序列号），找不到设备时给失败原因。</summary>
        public static volatile string LastDeviceInfo = "";

        // ---------------------------------------------------------------- 调度
        /// <summary>启动后台调度（主窗口启动时调用一次，UI 线程上只做登记，不阻塞）。</summary>
        public static void Start(AppSettings st)
        {
            lock (Gate)
            {
                _st = st;
                DisposeTimers();
                if (st == null || !st.PixelSync) { LastStatus = "未启用（@pixelSync=0）"; return; }

                _timer = new Timer(_ => SafeTick(), null, 20000, 20000);
                Log.Write("花再音响: 已启用后台同步（校时 " + Describe(st.PixelTimeMin) +
                          " / 天气 " + Describe(st.PixelWeatherMin) + "，定位=" + st.PixelLocMode + "）");

                if (st.PixelAutoStartSync)
                {
                    // 开机时设备/USB 可能还没就绪，等 8 秒再来一次；之后按间隔走
                    _bootTimer = new Timer(_ =>
                    {
                        try { _bootTimer?.Dispose(); } catch { }
                        SafeTick(true);
                    }, null, 8000, Timeout.Infinite);
                }
            }
        }

        /// <summary>设置改完以后调用：按新设置重新排班。</summary>
        public static void ApplyNow()
        {
            Start(_st);
        }

        public static void Stop()
        {
            lock (Gate)
            {
                DisposeTimers();
                LastStatus = "已停止（@pixelSync=0）";
            }
        }

        private static void DisposeTimers()
        {
            try { _timer?.Dispose(); } catch { }
            try { _bootTimer?.Dispose(); } catch { }
            _timer = null;
            _bootTimer = null;
        }

        private static void SafeTick(bool forceAll = false)
        {
            try
            {
                AppSettings st = _st;
                if (st == null || !st.PixelSync) return;

                DateTime now = DateTime.UtcNow;
                bool wantTime = st.PixelTimeMin > 0 && (now - _lastTimeSync).TotalMinutes >= st.PixelTimeMin;
                bool wantWeather = st.PixelWeatherMin > 0 && (now - _lastWeatherSync).TotalMinutes >= st.PixelWeatherMin;
                if (forceAll) { wantTime = st.PixelTimeMin > 0; wantWeather = st.PixelWeatherMin > 0; }
                if (!wantTime && !wantWeather) return;

                LastStatus = SyncNow(st, wantTime, wantWeather);
            }
            catch (Exception ex)
            {
                LastStatus = "同步异常：" + ex.Message;
                Log.Write("花再音响: 同步异常 " + ex);
            }
        }

        // ---------------------------------------------------------------- 对外动作
        /// <summary>
        /// 同步一次（校时 / 天气，可只做其一）。**同步阻塞，必须后台线程调用。**
        /// 返回给 UI/日志看的中文摘要（多行）。
        /// </summary>
        public static string SyncNow(AppSettings st, bool doTime, bool doWeather)
        {
            if (!Monitor.TryEnter(Gate, 0)) return "上一次同步还没结束，这次跳过";
            Busy = true;
            var sb = new StringBuilder();
            try
            {
                PixelBarDevice dev = PixelBarDevice.Find();
                if (dev == null)
                {
                    string e = "未找到花再音响（USB 是否插好/开机？）" + (string.IsNullOrEmpty(PixelBarDevice.LastError) ? "" : "：" + PixelBarDevice.LastError);
                    Log.Write("花再音响: " + e);
                    LastStatus = e;
                    return e;
                }

                using (dev)
                {
                    LastDeviceInfo = (string.IsNullOrEmpty(dev.ProductName) ? "EDIFIER 设备" : dev.ProductName) +
                                     (string.IsNullOrEmpty(dev.SerialNumber) ? "" : " · 序列号 " + dev.SerialNumber) +
                                     string.Format(" · PID=0x{0:X4}", dev.ProductId);

                    PixelBarCaps caps = DetectCaps(dev);
                    if (!caps.Ok)
                    {
                        Log.Write("花再音响: 能力协商失败 " + caps.Error);
                        LastStatus = "能力协商失败：" + caps.Error;
                        return LastStatus;
                    }
                    sb.AppendLine("设备: " + LastDeviceInfo);
                    sb.AppendLine(caps.ProtoLine);

                    if (doTime)
                    {
                        string t = SendTime(dev, caps, st);
                        sb.AppendLine(t);
                        if (t.StartsWith("✔", StringComparison.Ordinal)) _lastTimeSync = DateTime.UtcNow;
                        Log.Write("花再音响: 校时 " + t);
                    }
                    if (doWeather)
                    {
                        string w = SendWeather(dev, caps, st);
                        sb.AppendLine(w);
                        if (w.StartsWith("✔", StringComparison.Ordinal)) _lastWeatherSync = DateTime.UtcNow;
                        Log.Write("花再音响: 天气 " + w);
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("✘ 同步异常：" + ex.Message);
                Log.Write("花再音响: 同步异常 " + ex);
            }
            finally
            {
                LastStatus = sb.ToString().Trim();
                Busy = false;
                Monitor.Exit(Gate);
            }
            return LastStatus;
        }

        /// <summary>测试连接：查设备 + 能力，返回中文摘要（后台线程调用）。</summary>
        public static string Probe()
        {
            PixelBarDevice dev = PixelBarDevice.Find();
            if (dev == null)
                return "未找到花再音响（VID 0x2D99 / usage_page 0xXX14）。" +
                       (string.IsNullOrEmpty(PixelBarDevice.LastError) ? "" : Environment.NewLine + "原因：" + PixelBarDevice.LastError);
            using (dev)
            {
                var sb = new StringBuilder();
                sb.AppendLine("设备: " + (string.IsNullOrEmpty(dev.ProductName) ? "(无产品名)" : dev.ProductName));
                sb.AppendLine("序列号: " + (string.IsNullOrEmpty(dev.SerialNumber) ? "(无)" : dev.SerialNumber));
                sb.AppendLine(string.Format("PID: 0x{0:X4}", dev.ProductId));
                sb.AppendLine("路径: " + dev.Path);
                PixelBarCaps caps = DetectCaps(dev);
                if (caps.Ok) { sb.AppendLine(caps.ProtoLine); sb.AppendLine("时间校准变体: " + caps.Variant); }
                else sb.AppendLine("能力协商失败：" + caps.Error);
                LastDeviceInfo = sb.ToString().Trim();
                return sb.ToString().Trim();
            }
        }

        private static string CmdList(List<PixelBarReport> reps)
        {
            var sb2 = new StringBuilder();
            for (int i = 0; i < reps.Count; i++)
            {
                if (i > 0) sb2.Append(',');
                sb2.Append("0x").Append(reps[i].Cmd.ToString("X2"));
                if (reps[i].Payload != null) sb2.Append("(").Append(reps[i].Payload.Length).Append(")");
            }
            return sb2.ToString();
        }

        private static string Describe(int minutes)
        {
            if (minutes <= 0) return "关闭";
            if (minutes % 60 == 0) return (minutes / 60) + " 小时";
            return minutes + " 分钟";
        }

        // ---------------------------------------------------------------- 设备交互
        /// <summary>写一帧，等 120ms 让设备开始处理，再收集一段时间的上报。</summary>
        private static List<PixelBarReport> Send(PixelBarDevice dev, PixelBarCaps caps, byte cmd, byte[] payload, int waitMs, int settleMs = 120)
        {
            byte[] frame = PixelBarProtocol.BuildFrame(cmd, payload, caps.EncType, caps.XteaKey);
            dev.WriteFrame(frame);
            if (settleMs > 0) Thread.Sleep(settleMs);
            return dev.ReadReports(waitMs);
        }

        /// <summary>CM_65 取加密方式与单包上限，CM_D8 取时间校准变体（b20/b21/b26）。</summary>
        private static PixelBarCaps DetectCaps(PixelBarDevice dev)
        {
            var caps = new PixelBarCaps();
            try
            {
                // 1) 基础信息
                int enc = 0, maxSend = 64;
                bool got65 = false;
                List<PixelBarReport> r65 = Send(dev, caps, CmdBaseInfo, new byte[0], 1000, 60);
                foreach (PixelBarReport r in r65)
                {
                    if (r.Cmd != CmdBaseInfo || r.Payload == null || r.Payload.Length < 4) continue;
                    enc = r.Payload[1];
                    maxSend = (r.Payload[2] << 8) | r.Payload[3];
                    got65 = true;
                    break;
                }
                if (!got65)
                {
                    caps.Error += "；本窗口收到 " + r65.Count + " 帧[" + CmdList(r65) + "]";
                    caps.Error = "CM_65 无应答（音响没在命令通道上？换条 USB 口试试）" +
                                 "；设备层 LastError=" + (PixelBarDevice.LastError ?? "(空)");
                    return caps;
                }
                caps.EncType = (byte)enc;
                caps.MaxSend = maxSend <= 0 ? 64 : maxSend;
                if (caps.EncType == 0x31) caps.XteaKey = PixelBarProtocol.DeriveXteaKey(dev.ProductId, 0x2D99);

                // 2) 功能位 → 校时变体
                foreach (PixelBarReport r in Send(dev, caps, CmdFeature, new byte[0], 1000, 60))
                {
                    if (r.Cmd != CmdFeature || r.Payload == null || r.Payload.Length < 27) continue;
                    int b20 = (r.Payload[20] >> 5) & 1;
                    int b21 = r.Payload[21] & 1;
                    int b26 = (r.Payload[26] >> 3) & 1;
                    caps.Variant = b20 == 1 ? "b20" : (b21 == 1 ? "b21" : (b26 == 1 ? "b26" : ""));
                    caps.ProtoLine = string.Format(
                        "协议: 加密=0x{0:X2} 单包上限={1} | 校时能力 b20={2} b21={3} b26={4}",
                        caps.EncType, caps.MaxSend, b20, b21, b26);
                    break;
                }
                if (caps.Variant.Length == 0)
                {
                    caps.ProtoLine = string.Format("协议: 加密=0x{0:X2} 单包上限={1} | CM_D8 未声明校时能力", caps.EncType, caps.MaxSend);
                    caps.Error = "设备未声明时间校准能力（CM_D8 功能位全 0）";
                    return caps;
                }
                caps.Ok = true;
                return caps;
            }
            catch (Exception ex)
            {
                caps.Error = "设备交互异常：" + ex.Message;
                return caps;
            }
        }

        /// <summary>按设备声明的变体发 CM_77 校时；ACK[0]==1 成功、==2 要求重发（重试一次）。</summary>
        private static string SendTime(PixelBarDevice dev, PixelBarCaps caps, AppSettings st)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                byte[] payload = TimePayload(caps.Variant, st != null && st.Pixel12h != 0);
                if (payload == null) return "✘ 不支持的校时变体：" + caps.Variant;

                List<PixelBarReport> reps = Send(dev, caps, CmdTime, payload, 1500, 60);
                List<PixelBarReport> acks = new List<PixelBarReport>();
                foreach (PixelBarReport r in reps) if (r.Cmd == CmdTime) acks.Add(r);
                if (acks.Count == 0) return "✘ 校时无应答（指令可能已生效，设备不在时钟页时不回 ACK）";

                byte code = acks[0].Payload != null && acks[0].Payload.Length > 0 ? acks[0].Payload[0] : (byte)0xFF;
                if (code == 1) return "✔ 校时成功 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                if (code == 2) continue;   // 设备要求重发
                return "✘ 校时失败 ACK=" + code;
            }
            return "✘ 校时失败（设备连续要求重发）";
        }

        /// <summary>
        /// 按 CM_D8 的功能位拼校时载荷：
        ///   b20 = Unix 秒（UTC）4 字节大端
        ///   b21 = [时,分,秒,制式,上下午]
        ///   b26 = [年>>8, 年&0xFF, 月, 日, 时, 分, 秒, 制式, 上下午]（PixelBar 实测只支持这个）
        /// 制式：0=未指定 1=12 小时制 2=24 小时制；上下午：0=上午 1=下午。
        /// </summary>
        private static byte[] TimePayload(string variant, bool hour12)
        {
            DateTime now = DateTime.Now;
            byte hs = hour12 ? (byte)1 : (byte)2;
            byte mer = now.Hour < 12 ? (byte)0 : (byte)1;
            switch (variant)
            {
                case "b20":
                    {
                        long ts = new DateTimeOffset(now.ToUniversalTime()).ToUnixTimeSeconds();
                        return new byte[]
                        {
                            (byte)((ts >> 24) & 0xFF), (byte)((ts >> 16) & 0xFF),
                            (byte)((ts >> 8) & 0xFF), (byte)(ts & 0xFF)
                        };
                    }
                case "b21":
                    return new byte[] { (byte)now.Hour, (byte)now.Minute, (byte)now.Second, hs, mer };
                case "b26":
                    return new byte[]
                    {
                        (byte)((now.Year >> 8) & 0xFF), (byte)(now.Year & 0xFF),
                        (byte)now.Month, (byte)now.Day,
                        (byte)now.Hour, (byte)now.Minute, (byte)now.Second,
                        hs, mer
                    };
                default:
                    return null;
            }
        }

        /// <summary>
        /// CM_E7 查文本通道能力 → 拿文本截断长度与分包大小 → CM_E8 分包下发。
        /// 成功判据：E8 回 ACK payload[0]==1，**或**收到 0xEE/0x66 的屏刷新上报（设备对文本下发不一定回 ACK）。
        /// </summary>
        private static string SendWeather(PixelBarDevice dev, PixelBarCaps caps, AppSettings st)
        {
            PixelBarWeatherResult wx = PixelBarWeather.Fetch(st);
            if (!wx.Ok) return "✘ 取天气失败：" + wx.Error;

            string text = wx.Text;
            int maxChars = 80, pkgBytes = 50;

            // 1) 查通道能力（CM_E7，载荷 [source_id]）
            List<PixelBarReport> q = Send(dev, caps, CmdTextQuery, new byte[] { WeatherSourceId }, 1200, 60);
            foreach (PixelBarReport r in q)
            {
                if (r.Cmd != CmdTextQuery || r.Payload == null || r.Payload.Length < 4) continue;
                if (r.Payload[0] != WeatherSourceId) continue;
                if (r.Payload[1] > 0) maxChars = r.Payload[1];
                if (r.Payload[2] > 0) pkgBytes = r.Payload[2];
                break;
            }

            // 2) 截断 + 分包
            text = PixelBarWeather.TruncateUtf8(text.Replace("\n", "").Replace("\t", "").Trim(),
                maxChars, Math.Min(maxChars * 3, 255));
            byte[] data = Encoding.UTF8.GetBytes(text);
            if (data.Length > 255) { Array.Resize(ref data, 255); }
            int total = data.Length;

            var chunks = new List<byte[]>();
            for (int i = 0; i < total; i += pkgBytes)
            {
                int len = Math.Min(pkgBytes, total - i);
                var chunk = new byte[len];
                Array.Copy(data, i, chunk, 0, len);
                chunks.Add(chunk);
            }
            if (chunks.Count == 0) chunks.Add(new byte[0]);

            // 3) CM_E8 下发
            for (int idx = 0; idx < chunks.Count; idx++)
            {
                byte[] chunk = chunks[idx];
                var payload = new byte[2 + chunk.Length];
                payload[0] = WeatherSourceId;
                payload[1] = (byte)total;   // 注意：设备协议里总长度只有 1 字节（≤255）
                Array.Copy(chunk, 0, payload, 2, chunk.Length);

                List<PixelBarReport> reps = Send(dev, caps, CmdTextSet, payload, 1200, 350);
                bool ackOk = false, screenRefresh = false;
                foreach (PixelBarReport r in reps)
                {
                    if (r.Cmd == CmdTextSet && r.Payload != null && r.Payload.Length > 0 && r.Payload[0] == 1) ackOk = true;
                    if (r.Cmd == 0xEE || r.Cmd == 0x66) screenRefresh = true;
                }
                if (!ackOk && !screenRefresh && idx == chunks.Count - 1)
                    return "✘ 天气下发失败（第 " + (idx + 1) + " 包无 ACK/无屏刷新）";
            }

            string where = string.IsNullOrEmpty(wx.Where) ? "" : " ← " + wx.Where;
            return "✔ 天气已推送：「" + text + "」" + where;
        }
    }
}
