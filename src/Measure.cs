using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace AudioMon3tr
{
    /// <summary>
    /// 音频链路对比测试：放一段"0.8 秒 100Hz → 0.8 秒 8kHz"的双音，
    /// 同时从默认输出设备抓 loopback，算两个频点的实际电平。
    /// 用来客观比较 ① 外部 FxSound 与 ④ 内置 DSP 的响度/高低频差异，不靠耳朵猜。
    /// </summary>
    internal static class Measure
    {
        private const int Rate = 48000;

        public static void Run(double seconds, string captureDeviceHint = "")
        {
            if (seconds <= 0) seconds = 2.4;

            var log = new StringBuilder();
            float[] play = BuildSignal(seconds);
            var captured = new List<float>();

            using (var capture = CreateCapture(captureDeviceHint))
            {
                log.AppendLine("捕获设备: " + (captureDeviceHint == "" ? "(默认输出)" : captureDeviceHint));
                log.AppendLine("默认输出: " + SafeName());
                capture.DataAvailable += (s, e) =>
                {
                    int n = e.BytesRecorded / 4;
                    for (int i = 0; i < n; i++)
                        captured.Add(BitConverter.ToSingle(e.Buffer, i * 4));
                };
                capture.StartRecording();

                var provider = new RawSourceWaveStream(
                    new MemoryStream(FloatToBytes(play)), new WaveFormat(Rate, 32, 2));
                using (var output = new WasapiOut(AudioClientShareMode.Shared, 60))
                {
                    output.Init(provider);
                    output.Play();
                    System.Threading.Thread.Sleep((int)(seconds * 1000) + 400);
                    output.Stop();
                }
                capture.StopRecording();
            }

            System.Threading.Thread.Sleep(200);

            // 找两个音段：前半段找 100Hz，后半段找 8kHz
            double rmsAll = RmsDb(captured);
            double lowDb = ToneDb(captured, 100, 0.0, 0.5);
            double highDb = ToneDb(captured, 8000, 0.5, 1.0);

            log.AppendLine("播放电平: 两个音都是 -20 dBFS");
            log.AppendLine("录制总 RMS: " + rmsAll.ToString("0.0") + " dBFS");
            log.AppendLine("100 Hz 段电平: " + lowDb.ToString("0.0") + " dBFS");
            log.AppendLine("8 kHz 段电平: " + highDb.ToString("0.0") + " dBFS");
            log.AppendLine("高低频差: " + (highDb - lowDb).ToString("0.0") + " dB（越小越亮）");
            Console.WriteLine(log.ToString());
            try { File.WriteAllText(Path.Combine(MainForm.AppDir, "AudioMon3tr.measure.txt"), log.ToString(), new UTF8Encoding(true)); } catch { }
        }

        /// <summary>捕获指定名字（子串匹配）的设备；找不到就用默认设备。</summary>
        private static WasapiLoopbackCapture CreateCapture(string hint)
        {
            try
            {
                if (!string.IsNullOrEmpty(hint))
                {
                    using (var en = new MMDeviceEnumerator())
                    {
                        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                        {
                            if (d.FriendlyName != null && d.FriendlyName.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0)
                                return new WasapiLoopbackCapture(d);
                        }
                    }
                }
            }
            catch { }
            return new WasapiLoopbackCapture();
        }

        private static string SafeName()
        {
            try
            {
                using (var en = new MMDeviceEnumerator())
                    return en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).FriendlyName;
            }
            catch { return "?"; }
        }

        /// <summary>0~0.4s 静音、0.4~1.2s 100Hz、1.2~2.0s 8kHz、之后静音。</summary>
        private static float[] BuildSignal(double seconds)
        {
            int n = (int)(seconds * Rate);
            var buf = new float[n * 2];
            double amp = Math.Pow(10, -20 / 20.0);   // -20 dBFS
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / Rate;
                double v = 0;
                if (t >= 0.4 && t < 1.2) v = Math.Sin(2 * Math.PI * 100 * t) * amp;
                else if (t >= 1.2 && t < 2.0) v = Math.Sin(2 * Math.PI * 8000 * t) * amp;
                buf[i * 2] = (float)v;
                buf[i * 2 + 1] = (float)v;
            }
            return buf;
        }

        private static byte[] FloatToBytes(float[] samples)
        {
            var bytes = new byte[samples.Length * 4];
            Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        private static double RmsDb(List<float> s)
        {
            if (s.Count == 0) return -120;
            double sum = 0;
            for (int i = 0; i < s.Count; i++) sum += s[i] * (double)s[i];
            double rms = Math.Sqrt(sum / s.Count);
            return rms <= 1e-9 ? -120 : 20 * Math.Log10(rms);
        }

        /// <summary>在 [from,to] 区间内用 Goertzel 算目标频率的幅度（dBFS）。</summary>
        private static double ToneDb(List<float> s, double freq, double from, double to)
        {
            if (s.Count < 100) return -120;
            int start = (int)(s.Count * from);
            int end = (int)(s.Count * to);
            if (end > s.Count) end = s.Count;
            int n = end - start;
            if (n < 1000) return -120;

            // 只取左声道（0,2,4...）
            double w = 2 * Math.PI * freq / Rate;
            double coeff = 2 * Math.Cos(w), q1 = 0, q2 = 0;
            for (int i = start; i < end; i += 2)
            {
                double q0 = coeff * q1 - q2 + s[i];
                q2 = q1; q1 = q0;
            }
            double mag = Math.Sqrt(q1 * q1 + q2 * q2 - coeff * q1 * q2);
            double amp = mag * 2.0 / (n / 2.0);      // 平均到样本数
            if (amp <= 1e-9) return -120;
            return 20 * Math.Log10(amp);
        }
    }
}
