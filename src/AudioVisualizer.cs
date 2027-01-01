using System;
using System.Threading;
using NAudio.Dsp;
using NAudio.Wave;

namespace AudioMon3tr
{
    /// <summary>
    /// 实时音频电平（任务栏控件里"跳动的音频条"）。
    /// 做法：WASAPI loopback 抓系统输出 → 混单声道 → FFT → 按频段分组成 N 根柱子 → 峰值衰减。
    /// 只在控件可见时运行；设备切换/采集停止会自动重建。
    /// </summary>
    internal sealed class AudioVisualizer : IDisposable
    {
        public const int Bars = 18;

        private readonly float[] _levels = new float[Bars];
        private readonly float[] _peaks = new float[Bars];
        private readonly object _lock = new object();

        private WasapiLoopbackCapture _capture;
        private int _fftSize = 2048;
        private float[] _buffer = new float[2048];
        private int _bufferFill;
        private Complex[] _fft;
        private readonly float[] _window = new float[8192];

        private Thread _worker;
        private volatile bool _running;
        private DateTime _lastRestart = DateTime.MinValue;
        private DateTime _lastData = DateTime.UtcNow;

        public AudioVisualizer()
        {
            // Hann 窗
            for (int i = 0; i < _window.Length; i++)
                _window[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (_window.Length - 1))));
            _fft = new Complex[_fftSize];
        }

        /// <summary>取一份当前电平（0..1），长度固定 Bars。</summary>
        public void Snapshot(float[] dest)
        {
            if (dest == null) return;
            lock (_lock)
            {
                int n = Math.Min(dest.Length, Bars);
                for (int i = 0; i < n; i++) dest[i] = _levels[i];
            }
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _worker = new Thread(Loop) { IsBackground = true, Name = "AudioMon3tr.Viz" };
            _worker.Start();
        }

        public void Stop()
        {
            _running = false;
            try { _capture?.StopRecording(); } catch { }
        }

        private void Loop()
        {
            while (_running)
            {
                try
                {
                    bool stale = (DateTime.UtcNow - _lastData).TotalSeconds > 3;
                    if (_capture == null || (stale && _running))
                        RecreateCapture();
                    Thread.Sleep(120);
                }
                catch (Exception ex)
                {
                    Log.Write("viz 采集异常: " + ex.GetType().Name + ": " + ex.Message);
                    try { _capture?.Dispose(); } catch { }
                    _capture = null;
                    Thread.Sleep(1500);
                }
            }
        }

        private void RecreateCapture()
        {
            // 别太频繁重建
            if ((DateTime.UtcNow - _lastRestart).TotalSeconds < 2) { Thread.Sleep(400); return; }
            _lastRestart = DateTime.UtcNow;

            try { _capture?.Dispose(); } catch { }
            _capture = null;

            Log.Write("viz 开始采集（默认输出设备 loopback）");
            var cap = new WasapiLoopbackCapture();
            cap.DataAvailable += OnData;
            cap.RecordingStopped += (s, e) =>
            {
                if (e != null && e.Exception != null) Log.Write("viz 采集停止(异常): " + e.Exception.Message);
                try { cap.Dispose(); } catch { }
                if (_capture == cap) _capture = null;
            };
            cap.StartRecording();
            _capture = cap;
        }

        private void OnData(object sender, WaveInEventArgs e)
        {
            _lastData = DateTime.UtcNow;
            try
            {
                var fmt = ((WasapiLoopbackCapture)sender).WaveFormat;
                int ch = fmt.Channels;
                if (fmt.Encoding != WaveFormatEncoding.IeeeFloat) return;
                int bytesPerSample = 4;
                int frame = bytesPerSample * ch;
                int frames = e.BytesRecorded / frame;

                for (int f = 0; f < frames; f++)
                {
                    float sum = 0;
                    for (int c = 0; c < ch; c++)
                        sum += BitConverter.ToSingle(e.Buffer, f * frame + c * bytesPerSample);
                    float v = sum / ch;
                    _buffer[_bufferFill++] = v;
                    if (_bufferFill >= _fftSize)
                    {
                        Compute();
                        // 50% 重叠：把后半段挪到前面
                        Array.Copy(_buffer, _fftSize / 2, _buffer, 0, _fftSize / 2);
                        _bufferFill = _fftSize / 2;
                    }
                }
            }
            catch { }
        }

        private void Compute()
        {
            for (int i = 0; i < _fftSize; i++)
            {
                _fft[i].X = (float)(_buffer[i] * _window[i * _window.Length / _fftSize]);
                _fft[i].Y = 0;
            }
            FastFourierTransform.FFT(true, (int)Math.Log(_fftSize, 2), _fft);

            lock (_lock)
            {
                // 20Hz ~ 16kHz 对数分频，每根柱子取该频段最大值
                double nyquist = 24000.0;
                double fMin = 40, fMax = 16000;
                for (int b = 0; b < Bars; b++)
                {
                    double f0 = fMin * Math.Pow(fMax / fMin, (double)b / Bars);
                    double f1 = fMin * Math.Pow(fMax / fMin, (double)(b + 1) / Bars);
                    int i0 = Math.Max(1, (int)(f0 / nyquist * (_fftSize / 2)));
                    int i1 = Math.Min(_fftSize / 2 - 1, Math.Max(i0 + 1, (int)(f1 / nyquist * (_fftSize / 2))));

                    float peak = 0;
                    for (int i = i0; i <= i1; i++)
                    {
                        float mag = (float)Math.Sqrt(_fft[i].X * _fft[i].X + _fft[i].Y * _fft[i].Y);
                        if (mag > peak) peak = mag;
                    }
                    // 对数幅度 → 0..1（经验系数）
                    float level = (float)(Math.Log10(1 + peak * 90.0) / 1.6);   // 放大，条更明显
                    if (level < 0) level = 0;
                    if (level > 1) level = 1;

                    // 上升快、下降慢（峰值保持）
                    if (level > _peaks[b]) _peaks[b] = level;
                    else _peaks[b] = Math.Max(level, _peaks[b] * 0.82f);
                    _levels[b] = _peaks[b];
                }
            }
        }

        public void Dispose()
        {
            Stop();
            try { _capture?.Dispose(); } catch { }
            _capture = null;
        }
    }
}
