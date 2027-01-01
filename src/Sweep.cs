using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace AudioMon3tr
{
    /// <summary>
    /// 十段扫频测量：按调音预设的 10 个频点依次播放 -20 dBFS 单音，
    /// 从物理设备抓 loopback，算出每个频点相对 1 kHz 的响应。
    /// 用来把"听着低音重/人声鼻音"变成可计算的目标曲线差。
    /// </summary>
    internal static class Sweep
    {
        private const int Rate = 48000;
        public static readonly double[] Freqs = { 62.5, 115, 250, 450, 630, 1250, 2700, 5300, 7500, 13000 };

        public static void Run(string captureHint, double secPerTone = 0.45)
        {
            if (secPerTone < 0.25) secPerTone = 0.25;
            int toneSamples = (int)(secPerTone * Rate);
            int gapSamples = (int)(0.05 * Rate);
            int n = toneSamples * Freqs.Length + gapSamples * (Freqs.Length - 1);
            var play = new float[n * 2];
            double amp = Math.Pow(10, -20 / 20.0);
            for (int b = 0; b < Freqs.Length; b++)
            {
                int start = b * (toneSamples + gapSamples);
                for (int i = 0; i < toneSamples; i++)
                {
                    double t = (double)i / Rate;
                    double v = Math.Sin(2 * Math.PI * Freqs[b] * t) * amp;
                    int idx = (start + i) * 2;
                    if (idx + 1 >= play.Length) break;
                    play[idx] = (float)v;
                    play[idx + 1] = (float)v;
                }
            }

            var captured = new List<float>();
            using (var capture = CreateCapture(captureHint))
            {
                capture.DataAvailable += (s, e) =>
                {
                    int cnt = e.BytesRecorded / 4;
                    for (int i = 0; i < cnt; i++) captured.Add(BitConverter.ToSingle(e.Buffer, i * 4));
                };
                capture.StartRecording();
                var provider = new RawSourceWaveStream(new MemoryStream(FloatToBytes(play)), new WaveFormat(Rate, 32, 2));
                using (var output = new WasapiOut(AudioClientShareMode.Shared, 60))
                {
                    output.Init(provider);
                    output.Play();
                    System.Threading.Thread.Sleep((int)((double)n / Rate * 1000) + 900);
                    output.Stop();
                }
                capture.StopRecording();
            }
            System.Threading.Thread.Sleep(300);

            var sb = new StringBuilder();
            sb.AppendLine("# 十段扫频（-20 dBFS 单音，捕获设备=" + (string.IsNullOrEmpty(captureHint) ? "默认输出" : captureHint) + "）");
            sb.AppendLine("# 频点\t实测dBFS\t相对1k");
            var level = new double[Freqs.Length];
            for (int b = 0; b < Freqs.Length; b++)
                level[b] = MaxTone(captured, Freqs[b]);

            double mid = InterpRef(level, 630, 1250);
            for (int b = 0; b < Freqs.Length; b++)
            {
                double rel = level[b] - mid;
                sb.AppendLine(Freqs[b].ToString("0.#") + "\t" + level[b].ToString("0.0") + "\t" + rel.ToString("+0.0;-0.0;0.0"));
            }
            Console.WriteLine(sb.ToString());
            try { File.WriteAllText(Path.Combine(MainForm.AppDir, "AudioMon3tr.sweep.txt"), sb.ToString(), new UTF8Encoding(true)); } catch { }
        }

        /// <summary>1 kHz 参考：630 与 1250 的中点（按对数频率插值）。</summary>
        private static double InterpRef(double[] level, double f1, double f2)
        {
            int i1 = Array.IndexOf(Freqs, f1), i2 = Array.IndexOf(Freqs, f2);
            if (i1 < 0 || i2 < 0) return level[0];
            return (level[i1] + level[i2]) / 2.0;
        }

        /// <summary>滑动窗找该频率最大能量（每个音是单独播放的，最大值就属于它自己那段）。</summary>
        private static double MaxTone(List<float> s, double freq)
        {
            if (s.Count < 4800) return -120;
            int win = (int)(0.2 * Rate);      // 0.2s 窗
            int hop = (int)(0.05 * Rate);
            double w = 2 * Math.PI * freq / Rate;
            double coeff = 2 * Math.Cos(w);
            double best = 0;
            for (int start = 0; start + win < s.Count; start += hop)
            {
                double q1 = 0, q2 = 0;
                for (int i = start; i < start + win; i += 2)
                {
                    double q0 = coeff * q1 - q2 + s[i];
                    q2 = q1; q1 = q0;
                }
                double mag = Math.Sqrt(Math.Max(0, q1 * q1 + q2 * q2 - coeff * q1 * q2));
                if (mag > best) best = mag;
            }
            double amp = best * 2.0 / (win / 2.0);
            return amp <= 1e-9 ? -120 : 20 * Math.Log10(amp);
        }

        private static float[] BuildSilence(int samples)
        {
            return new float[samples * 2];
        }

        private static WasapiLoopbackCapture CreateCapture(string hint)
        {
            try
            {
                if (!string.IsNullOrEmpty(hint))
                {
                    using (var en = new MMDeviceEnumerator())
                        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                            if (d.FriendlyName != null && d.FriendlyName.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0)
                                return new WasapiLoopbackCapture(d);
                }
            }
            catch { }
            return new WasapiLoopbackCapture();
        }

        private static byte[] FloatToBytes(float[] samples)
        {
            var bytes = new byte[samples.Length * 4];
            Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
            return bytes;
        }
    }
}
