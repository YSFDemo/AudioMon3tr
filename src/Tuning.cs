using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AudioMon3tr
{
    /// <summary>一个 EQ 频段：中心频率 + 增益（dB）。用 GraphicEQ 表达，不需要 Q。</summary>
    public class EqBand
    {
        public double Freq;
        public double Gain;
        public EqBand() { }
        public EqBand(double f, double g) { Freq = f; Gain = g; }
    }

    /// <summary>一套调音预设 = 前级增益 + 若干频段。（对应 FxSound 的"预设"概念）</summary>
    public class TunePreset
    {
        public string Name = "";
        public double Preamp = 0;                 // <=0，防止正增益削顶

        // ---- 仿 FxSound 的那几项 ----
        public double MainVol = 0;        // 主音量 dB（-12..+12）
        public double Bass = 0;           // 低音增强 dB（0..12）→ 低架滤波器
        public double Clarity = 0;        // 清晰度 dB（0..12）→ 高架滤波器
        public double Surround = 0;       // 环绕声 0..100 → 左右交叉混合
        public double Ambience = 0;       // 环境（混响）0..100 —— EAPO 做不到，仅 FxSound 引擎生效
        public double Dynamic = 0;        // 动态增强 0..100 —— EAPO 做不到，仅 FxSound 引擎生效
        public double VolumeLevel = 0;    // 音量均衡 dB（0..12）—— EAPO 做不到，仅 FxSound 引擎生效
        public double Balance = 0;        // 声道平衡 -1(左) .. +1(右)
        public double Q = 1.0;            // 滤波器 Q（0.3..3.0）
        public int BandCount = 10;        // 波段数：10 / 15 / 31
        // 来源 .fac 路径：用 FxSound 官方 DSP 时直接交给它 loadPreset，效果量 100% 一致
        public string FacPath = "";

        public List<EqBand> Bands = new List<EqBand>();

        public TunePreset Clone()
        {
            var p = new TunePreset
            {
                Name = Name, Preamp = Preamp,
                MainVol = MainVol, Bass = Bass, Clarity = Clarity, Surround = Surround,
                Ambience = Ambience, Dynamic = Dynamic, VolumeLevel = VolumeLevel,
                Balance = Balance, Q = Q, BandCount = BandCount
            };
            foreach (var b in Bands) p.Bands.Add(new EqBand(b.Freq, b.Gain));
            return p;
        }

        /// <summary>FxSound 那 10 段的默认频点（和 demo6 的 .fac 完全一致，方便直接导入）。</summary>
        public static readonly double[] DefaultFreqs =
            { 62.5, 115, 250, 450, 630, 1250, 2700, 5300, 7500, 13000 };

        /// <summary>15 段 ISO。</summary>
        public static readonly double[] Freqs15 =
            { 25, 40, 63, 100, 160, 250, 400, 630, 1000, 1600, 2500, 4000, 6300, 10000, 16000 };

        /// <summary>31 段 ISO。</summary>
        public static readonly double[] Freqs31 =
            { 20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800,
              1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 16000, 20000 };

        public static double[] FreqsFor(int count)
        {
            if (count == 15) return Freqs15;
            if (count == 31) return Freqs31;
            return DefaultFreqs;
        }

        /// <summary>
        /// 按波段数重建频段。
        /// 关键：要在对数频率轴上做线性插值，而不是"对不上就清零"——
        /// 否则从 10 段切到 31 段 ISO 时，62.5/115/450/2700/5300/7500/13000 这些
        /// 不在 ISO 网格上的频段会被全部清 0，用户的曲线直接被毁掉（实测踩过）。
        /// </summary>
        public void RebuildBands(int count)
        {
            var old = new List<EqBand>(Bands);
            old.Sort((a, b) => a.Freq.CompareTo(b.Freq));
            var news = new List<EqBand>();
            foreach (double f in FreqsFor(count))
                news.Add(new EqBand(f, InterpolateGain(old, f)));
            Bands = news;
            BandCount = count;
        }

        /// <summary>在旧曲线上按对数频率插值出某个频点的增益（超出两端则取端点值）。</summary>
        private static double InterpolateGain(List<EqBand> pts, double freq)
        {
            if (pts == null || pts.Count == 0) return 0;
            if (pts.Count == 1) return pts[0].Gain;
            if (freq <= pts[0].Freq) return pts[0].Gain;
            if (freq >= pts[pts.Count - 1].Freq) return pts[pts.Count - 1].Gain;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                double f1 = pts[i].Freq, f2 = pts[i + 1].Freq;
                if (freq < f1 || freq > f2) continue;
                if (Math.Abs(f2 - f1) < 0.0001) return pts[i].Gain;
                double t = (Math.Log(freq) - Math.Log(f1)) / (Math.Log(f2) - Math.Log(f1));
                return pts[i].Gain + (pts[i + 1].Gain - pts[i].Gain) * t;
            }
            return 0;
        }

        public static TunePreset Flat(string name)
        {
            var p = new TunePreset { Name = name };
            foreach (double f in DefaultFreqs) p.Bands.Add(new EqBand(f, 0));
            return p;
        }

        /// <summary>把频段对齐到当前波段数（缺失的补 0），并保持按频率排序。</summary>
        public void Normalize()
        {
            int cnt = BandCount == 15 ? 15 : (BandCount == 31 ? 31 : 10);
            BandCount = cnt;
            var std = TunePreset.FreqsFor(cnt);
            var news = new List<EqBand>();
            foreach (double f in std)
            {
                double g = 0;
                foreach (var b in Bands)
                    if (Math.Abs(b.Freq - f) < 0.51) { g = b.Gain; break; }
                news.Add(new EqBand(f, g));
            }
            // 保留不在标准网格上的自定义频点
            foreach (var b in Bands)
            {
                bool isStd = false;
                foreach (double f in std) if (Math.Abs(b.Freq - f) < 0.51) { isStd = true; break; }
                if (!isStd) news.Add(new EqBand(b.Freq, b.Gain));
            }
            news.Sort((a, b) => a.Freq.CompareTo(b.Freq));
            Bands = news;
        }

        /// <summary>渲染成一段 Equalizer APO 配置（不含 Device 行）。</summary>
        public string ToEapoLines()
        {
            var sb = new StringBuilder();
            double totalPre = Preamp + MainVol;
            double head = 0;                                  // 各项增强带来的额外电平，统一留余量
            if (Bass > 0) head += Bass * 0.35;
            if (Clarity > 0) head += Clarity * 0.25;
            if (Surround > 0) head += 3.0;
            if (Math.Abs(totalPre) > 0.01 || head > 0.01)
                sb.AppendLine("Preamp: " + Fmt(totalPre - head) + " dB");

            if (Math.Abs(Bass) > 0.05) sb.AppendLine("Filter: ON LS Fc 105 Hz Gain " + Fmt(Bass) + " dB");
            if (Math.Abs(Clarity) > 0.05) sb.AppendLine("Filter: ON HS Fc 3500 Hz Gain " + Fmt(Clarity) + " dB");

            if (Surround > 0.5)
            {
                double w = Math.Min(0.35, Surround / 100.0 * 0.35);
                sb.AppendLine("Copy: L=L+" + Fmt(w) + "*R R=R+" + Fmt(w) + "*L");
            }
            if (Math.Abs(Balance) > 0.01)
            {
                double gl = Balance > 0 ? (1 - Balance) : 1.0;
                double gr = Balance < 0 ? (1 + Balance) : 1.0;
                sb.AppendLine("Copy: L=L*" + Fmt(gl) + " R=R*" + Fmt(gr));
            }

            // EQ 用参数均衡（PK），Q 才有意义；0 dB 的频段不输出
            int n = 0;
            foreach (var b in Bands)
            {
                if (Math.Abs(b.Gain) < 0.05) continue;
                n++;
                sb.AppendLine("Filter " + n + ": ON PK Fc " + Fmt(b.Freq) + " Hz Gain " + Fmt(b.Gain) + " dB Q " + Fmt(Q));
            }
            if (Ambience > 0.5 || Dynamic > 0.5 || VolumeLevel > 0.5)
                sb.AppendLine("# 环境/动态增强/音量均衡：Equalizer APO 做不到，切回 FxSound 引擎才生效");
            if (n == 0 && Math.Abs(totalPre) < 0.01 && head < 0.01 && Surround < 0.5 && Math.Abs(Balance) < 0.01)
                sb.AppendLine("# 全部为 0（不处理）");
            return sb.ToString();
        }

        /// <summary>渲染成 GraphicEQ 一行（保留给外部工具/预览用）。</summary>
        public string ToGraphicEQ()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < Bands.Count; i++)
            {
                if (i > 0) sb.Append("; ");
                sb.Append(Fmt(Bands[i].Freq)).Append(' ').Append(Fmt(Bands[i].Gain));
            }
            return "GraphicEQ: " + sb;
        }

        private static string Fmt(double d)
        {
            return d.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 调音预设的存取 + 从 FxSound 的 .fac 导入 + 生成 Equalizer APO 配置。
    ///
    /// 为什么用 Equalizer APO 而不是自己写 DSP：
    ///   要让"所有程序的声音"都过一遍 EQ，必须插进系统音频链路（APO 或虚拟声卡）。
    ///   自写虚拟声卡需要签名驱动，不现实；Equalizer APO 是现成的签名 APO，
    ///   配置就是纯文本（Device: 分设备块、GraphicEQ: 图形均衡、Preamp:），
    ///   而且配置目录里的文件一改就自动重载 —— 我们只要生成这个文件即可。
    ///   好处：切设备时零动作（APO 自己按设备匹配），不会有 spawn、不会有断音。
    /// </summary>
    public static class Tuning
    {
        public static string Folder
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioMon3tr");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        public static string PresetFile { get { return Path.Combine(Folder, "tuning.txt"); } }

        // ---------------- 存取（制表符分隔，和主配置风格一致） ----------------
        //
        //   # 注释
        //   @preset=名字<TAB>Preamp
        //   <TAB>频点<TAB>增益
        //
        public static List<TunePreset> Load()
        {
            var list = new List<TunePreset>();
            try
            {
                if (!File.Exists(PresetFile)) return Defaults();
                foreach (string raw in File.ReadAllLines(PresetFile, Encoding.UTF8))
                {
                    string line = raw.TrimEnd('\r');
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    string[] f = line.Split('\t');
                    if (line.StartsWith("@preset="))
                    {
                        var p = new TunePreset { Name = f[0].Substring("@preset=".Length) };
                        p.Preamp = GetD(f, 1, 0);
                        p.MainVol = GetD(f, 2, 0);
                        p.Bass = GetD(f, 3, 0);
                        p.Clarity = GetD(f, 4, 0);
                        p.Surround = GetD(f, 5, 0);
                        p.Ambience = GetD(f, 6, 0);
                        p.Dynamic = GetD(f, 7, 0);
                        p.VolumeLevel = GetD(f, 8, 0);
                        p.Balance = GetD(f, 9, 0);
                        p.Q = GetD(f, 10, 1.0);
                        int bc = (int)GetD(f, 11, 10);
                        p.BandCount = (bc == 15 || bc == 31) ? bc : 10;
                        list.Add(p);
                    }
                    else if (f.Length >= 2 && list.Count > 0)
                    {
                        double fr, g;
                        if (double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out fr) &&
                            double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out g))
                            list[list.Count - 1].Bands.Add(new EqBand(fr, g));
                    }
                }
            }
            catch { }
            if (list.Count == 0) return Defaults();
            foreach (var p in list) p.Normalize();
            ResolveFacPaths(list);
            return list;
        }

        private static double GetD(string[] f, int i, double def)
        {
            if (f == null || i >= f.Length) return def;
            double v;
            return double.TryParse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        private static string N(double d)
        {
            return d.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>读 .fac 里的 5 个效果量（Main 0..4，官方范围 0..127），归一化成 0..1。</summary>
        public static double[] ReadFacEffects(string path)
        {
            var r = new double[5];
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return r;
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    int c = line.IndexOf(':');
                    if (c <= 0) continue;
                    string val = line.Substring(0, c).Trim();
                    string key = line.Substring(c + 1).Trim();
                    if (!key.StartsWith("Main", StringComparison.OrdinalIgnoreCase)) continue;
                    int idx;
                    if (!int.TryParse(key.Substring(4).Trim(), out idx) || idx < 0 || idx > 4) continue;
                    double v;
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                        r[idx] = Math.Max(0, Math.Min(1, v / 127.0));
                }
            }
            catch { }
            return r;
        }

        /// <summary>
        /// 给预设补上来源 .fac 路径：按名字去 FxSound 预设目录找同名文件。
        /// 为什么要这样：用 FxSound 官方 DSP 时，直接 loadPreset(.fac) 才能拿到
        /// 和 FxSound 完全一样的效果量（清晰度/动态/低音…）；只给 EQ 会丢掉那些。
        /// </summary>
        public static void ResolveFacPaths(List<TunePreset> presets)
        {
            if (presets == null) return;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                      "FxSound", "Presets");
            if (!Directory.Exists(dir)) return;
            foreach (var p in presets)
            {
                if (!string.IsNullOrEmpty(p.FacPath) && File.Exists(p.FacPath)) continue;
                try
                {
                    string cand = Path.Combine(dir, p.Name + ".fac");
                    if (File.Exists(cand)) { p.FacPath = cand; SyncEffectsFromFac(p); continue; }
                    // 名字里可能有 " #2" 之类的去重后缀
                    int hash = p.Name.IndexOf(" #", StringComparison.Ordinal);
                    if (hash > 0)
                    {
                        cand = Path.Combine(dir, p.Name.Substring(0, hash) + ".fac");
                        if (File.Exists(cand)) { p.FacPath = cand; SyncEffectsFromFac(p); }
                    }
                }
                catch { }
            }
        }

        /// <summary>
        /// 把 .fac 的效果量同步到预设的面板字段（只在这些字段还全是 0 时做一次）。
        /// 这样面板滑杆显示的就是 FxSound 里真实的值，改了也能真正作用到官方 DSP。
        /// </summary>
        private static void SyncEffectsFromFac(TunePreset p)
        {
            if (p == null) return;
            bool untouched = Math.Abs(p.Clarity) < 0.01 && Math.Abs(p.Bass) < 0.01 &&
                             Math.Abs(p.Surround) < 0.01 && Math.Abs(p.Ambience) < 0.01 &&
                             Math.Abs(p.Dynamic) < 0.01;
            if (!untouched) return;
            double[] fx = ReadFacEffects(p.FacPath);
            p.Clarity = fx[0] * 12.0;    // 0..1 → 0..12 dB
            p.Ambience = fx[1] * 100.0;  // 0..1 → 0..100
            p.Surround = fx[2] * 100.0;
            p.Dynamic = fx[3] * 100.0;
            p.Bass = fx[4] * 12.0;
        }

        public static bool Save(List<TunePreset> presets)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# AudioMon3tr 调音预设（制表符分隔，可用记事本直接改）");
                sb.AppendLine("# @preset=名称<TAB>前级dB   然后每行: 频点<TAB>增益dB");
                foreach (var p in presets)
                {
                    sb.Append("@preset=").Append(p.Name).Append('\t')
                      .Append(p.Preamp.ToString("0.##", CultureInfo.InvariantCulture)).Append("\r\n");
                    foreach (var b in p.Bands)
                        sb.Append(b.Freq.ToString("0.##", CultureInfo.InvariantCulture)).Append('\t')
                          .Append(b.Gain.ToString("0.##", CultureInfo.InvariantCulture)).Append("\r\n");
                }
                File.WriteAllText(PresetFile, sb.ToString(), new UTF8Encoding(true));
                return true;
            }
            catch { return false; }
        }

        /// <summary>首次使用的默认预设：平坦 + 从 demo6 导入的等效 EQ（如果能在 FxSound 目录找到 demo6.fac）。</summary>
        public static List<TunePreset> Defaults()
        {
            var list = new List<TunePreset>();
            list.Add(TunePreset.Flat("平坦"));
            var demo = ImportFac(null);
            if (demo != null) list.Add(demo);
            return list;
        }

        // ---------------- 从 FxSound 的 .fac 导入 ----------------
        /// <summary>
        /// 读 FxSound 的预设文件，把它那 10 段 EQ 搬过来（效果量不搬 —— 颤音就是那几个效果量造成的）。
        /// path 为空时自动找 demo6.fac。
        /// </summary>
        public static TunePreset ImportFac(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    string[] cands = new string[]
                    {
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                     "FxSound", "Presets", "demo6.fac"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                     "FxSound", "Presets", "demo6-EQ.fac")
                    };
                    foreach (string c in cands) if (File.Exists(c)) { path = c; break; }
                }
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

                string text = File.ReadAllText(path);
                string[] lines = text.Replace("\r", "").Split('\n');
                var p = new TunePreset { Name = Path.GetFileNameWithoutExtension(path) };

                double curFreq = 0;
                bool inBand = false;
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;

                    // "Band 3" 这种行：进入一个新频段
                    if (line.StartsWith("Band", StringComparison.OrdinalIgnoreCase)) { inBand = true; curFreq = 0; continue; }

                    int colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    string num = line.Substring(0, colon).Trim();
                    string key = line.Substring(colon + 1).Trim();
                    double v;
                    if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;

                    if (inBand && key.Equals("CF", StringComparison.OrdinalIgnoreCase)) curFreq = v;
                    else if (inBand && key.Equals("Boost/Cut", StringComparison.OrdinalIgnoreCase) && curFreq > 0)
                    {
                        p.Bands.Add(new EqBand(curFreq, v));
                        inBand = false;
                    }
                }
                p.FacPath = path;
                if (p.Bands.Count == 0) return null;
                p.Normalize();
                p.Name = "导入-" + p.Name;
                return p;
            }
            catch { return null; }
        }

        /// <summary>
        /// 从热键项里生成「设备 → 预设」映射（界面和 CLI 共用这一份逻辑）。
        /// 热键项里填的预设名如果在内置预设里找不到，会退而按"名字包含"匹配，
        /// 再退到"第一个导入的预设"，最后退到「平坦」——这样从 FxSound 切过来不用手工改名。
        /// </summary>
        public static List<KeyValuePair<string, TunePreset>> BuildDeviceMap(
            List<HotkeyItem> items, List<TunePreset> presets, out List<string> missing, out List<string> notes)
        {
            var map = new List<KeyValuePair<string, TunePreset>>();
            missing = new List<string>();
            notes = new List<string>();
            if (items == null || presets == null || presets.Count == 0) return map;

            foreach (var it in items)
            {
                if (it.Type != Kind.Audio || string.IsNullOrEmpty(it.Device) || string.IsNullOrEmpty(it.FxPreset)) continue;

                var p = presets.Find(x => string.Equals(x.Name, it.FxPreset, StringComparison.OrdinalIgnoreCase));
                if (p == null)
                {
                    p = presets.Find(x => x.Name.IndexOf(it.FxPreset, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (p == null) p = presets.Find(x => x.Name.StartsWith("导入-", StringComparison.OrdinalIgnoreCase));
                    if (p == null) p = presets.Find(x => x.Name == "平坦");
                    if (p != null)
                        notes.Add("「" + it.FxPreset + "」没有同名预设，自动用了「" + p.Name + "」");
                }
                if (p == null) { missing.Add(it.FxPreset); continue; }

                // 同一台设备只留一条
                if (map.Exists(x => string.Equals(x.Key, it.Device, StringComparison.OrdinalIgnoreCase))) continue;
                map.Add(new KeyValuePair<string, TunePreset>(it.Device, p));
            }
            return map;
        }

        /// <summary>
        /// 把 FxSound 预设目录里的所有 .fac 一次性导入（只搬 10 段 EQ，不搬效果量）。
        /// 预设名直接用文件名（demo6 / CS2 / demo6-EQ …），这样热键项里「预设」列
        /// 填的原 FxSound 预设名能直接对上，不用手工改名。
        /// 返回这次真正新增的预设名。
        /// </summary>
        public static List<string> ImportAllFromFxSound(List<TunePreset> into, out int skipped)
        {
            var added = new List<string>();
            skipped = 0;
            if (into == null) return added;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                      "FxSound", "Presets");
            if (!Directory.Exists(dir)) return added;

            foreach (string f in Directory.GetFiles(dir, "*.fac"))
            {
                var p = ImportFac(f);
                if (p == null) { skipped++; continue; }
                // ImportFac 会加 "导入-" 前缀，这里改回文件名，方便和热键项里的预设名对上
                p.Name = Path.GetFileNameWithoutExtension(f);

                // 已经存在同名（或旧的 "导入-X"）就算导入过；如果是旧的 "导入-X"，直接改名成 X
                bool exists = false;
                foreach (var q in into)
                {
                    string qn = q.Name.StartsWith("导入-") ? q.Name.Substring(3) : q.Name;
                    if (!string.Equals(qn, p.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    exists = true;
                    if (q.Name.StartsWith("导入-")) q.Name = p.Name;    // 统一成文件名
                    break;
                }
                if (exists) { skipped++; continue; }

                into.Add(p);
                added.Add(p.Name);
            }

            // 清掉旧的 "导入-X"（如果现在有同名的 X 了，避免重复）
            for (int i = into.Count - 1; i >= 0; i--)
            {
                if (!into[i].Name.StartsWith("导入-")) continue;
                string bare = into[i].Name.Substring(3);
                if (into.Exists(x => !x.Name.StartsWith("导入-") &&
                                     string.Equals(x.Name, bare, StringComparison.OrdinalIgnoreCase)))
                    into.RemoveAt(i);
            }
            return added;
        }

        /// <summary>
        /// 把设备名转成 Equalizer APO 的 Device 匹配串。
        /// 为什么要转：EAPO 的 Device 匹配是把 pattern 按空格拆成若干"词"，
        /// 要求全部出现在 "设备名 连接名 GUID" 里；
        /// 实测「扬声器 (花再 Halo PixelBar)」这种带括号的完整名字**匹配不上**，
        /// 导致整段 EQ 从来没生效过（用户反馈"效果没用"的真正原因）。
        /// 可靠写法：用端点 GUID（带大括号），它是单个词、且一定出现在匹配串里。
        /// </summary>
        // 设备名 → GUID 缓存。COM 枚举偶尔会返回空（线程模型/服务刚重启），
        // 以前这时候会退化成"去掉括号的名字"，而 EAPO 按空格拆词匹配时那种名字根本匹配不上，
        // 整段 EQ 就静默失效了 —— 用户听到的是"没处理的原声"，还以为预设坏了。
        // 现在：先用缓存里的 GUID，实在没有就写带引号的完整设备名（EAPO 支持引号）。
        private static readonly Dictionary<string, string> _deviceGuidCache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string DevicePattern(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName)) return "all";
            try
            {
                var ep = AudioEndpoints.FindByName(EDataFlow.eRender, deviceName);
                if (ep != null && !string.IsNullOrEmpty(ep.Id))
                {
                    string full = "{" + ep.Id.Trim('{', '}') + "}";
                    // 端点 ID 常见形如 {0.0.0.00000000}.{f70f1bcd-...}，
                    // 实测 EAPO 只认后半段那个 GUID，整串反而匹配不上。
                    int k = full.LastIndexOf("}.{", StringComparison.Ordinal);
                    string g = k >= 0 ? full.Substring(k + 2) : full;
                    _deviceGuidCache[deviceName] = g;
                    return g;
                }
            }
            catch { }

            string cached;
            if (_deviceGuidCache.TryGetValue(deviceName, out cached) && !string.IsNullOrEmpty(cached))
                return cached;

            // 冷启动且枚举失败：写完整设备名（带括号），EAPO 用引号括起来就能匹配
            string quoted = "\"" + deviceName.Replace("\"", "") + "\"";
            Log.Write("Equalizer APO: 暂时查不到「" + deviceName + "」的 GUID，先用引号设备名写入");
            return quoted;
        }

        /// <summary>
        /// 写 FxSound 官方 DSP（VST 插件）的参数文件。
        /// 插件每 ~250ms 会检查这个文件的改动，所以改完约 0.25 秒后生效。
        /// 关键：如果有来源 .fac，就直接让 DSP loadPreset，效果量和 FxSound 完全一致；
        ///       然后我们再覆盖 10 段 EQ（我们的曲线）。
        /// </summary>
        public static bool WriteFxDspParams(TunePreset p, string paramsPath)
        {
            if (p == null || string.IsNullOrEmpty(paramsPath)) return false;
            try
            {
                var sb = new StringBuilder();
                sb.Append("# 由 AudioMon3tr 生成：预设 ").Append(p.Name).AppendLine();
                // 不写 preset=：插件里 loadPreset 会在音频线程读文件，会把 audiodg 卡死。
                // 效果量改用下面的显式键，由插件逐项 setEffectValue。

                // 效果量：始终用面板里的值（面板值已从 .fac 同步过，所以和 FxSound 一致）
                // 关键：插件内部 setEffectValue 会再 /10（DfxDspPrivate.cpp 里写死的），
                // 所以这里必须写 0..10 的比例；以前写 0..1 → 效果被削到 1/10，
                // 内置 DSP 听起来"几乎没作用、很难听"（2026-11-16 用户反馈的根因）。
                sb.Append("fidelity=").AppendLine(Fmt((p.Clarity < 0 ? 0 : p.Clarity) / 12.0 * 10.0));
                sb.Append("ambience=0").AppendLine();   // Ambience>0 实测会卡死 DSP，强制 0
                sb.Append("surround=").AppendLine(Fmt(p.Surround / 100.0 * 10.0));
                sb.Append("dynamic=").AppendLine(Fmt(p.Dynamic / 100.0 * 10.0));
                sb.Append("bass=").AppendLine(Fmt((p.Bass < 0 ? 0 : p.Bass) / 12.0 * 10.0));

                sb.Append("vollevel=").AppendLine(Fmt(p.VolumeLevel));
                sb.Append("master=").AppendLine(Fmt(p.MainVol));

                // 10 段 EQ（我们的曲线）——给了就会覆盖 .fac 自带的 EQ
                for (int i = 0; i < p.Bands.Count && i < 10; i++)
                    sb.Append("eq").Append(i).Append('=').AppendLine(Fmt(p.Bands[i].Gain));

                sb.AppendLine("power=1");

                // 插件在后台读这个文件，切设备时 APO 正在重载，锁住的时间比想象长（实测 360ms 不够，
                // 日志里会连续刷「FxSound DSP 参数刷新失败」）→ 拉到 ~2.4 秒。
                string tmp = paramsPath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                bool ok = false;
                for (int attempt = 0; attempt < 30; attempt++)
                {
                    try { File.Copy(tmp, paramsPath, true); ok = true; break; }
                    catch { System.Threading.Thread.Sleep(80); }
                }
                try { File.Delete(tmp); } catch { }
                return ok;
            }
            catch { return false; }
        }

        private static string Fmt(double d)
        {
            return d.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string Fmt01(double v)
        {
            if (v < 0) v = 0;
            if (v > 1) v = 1;
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        // ---------------- 生成 Equalizer APO 配置 ----------------
        /// <summary>
        /// 把「设备名 → 预设」映射整体写进 Equalizer APO 的配置文件。
        /// 一次写全：之后切设备不需要任何动作，APO 自己按 Device 匹配。
        /// </summary>
        /// <summary>解析某台设备最终走哪条链路（""=跟随全局）。GUI 和 CLI 共用，避免分叉。</summary>
        public static string ResolveChain(bool builtin, bool fxDsp, bool freeVst, string itemChain)
        {
            if (!string.IsNullOrEmpty(itemChain)) return itemChain.Trim().ToLowerInvariant();
            if (!builtin) return "fxsound";
            if (fxDsp) return "official";
            if (freeVst) return "freevst";
            return "native";
        }

        /// <summary>免费 VST 近似用的插件（只收实际存在的）。</summary>
        public static List<string> FreeVstDlls()
        {
            var list = new List<string>();
            try
            {
                string d = EqualizerApo.LocateConfigDir();
                if (string.IsNullOrEmpty(d)) return list;
                string vstDir = Path.Combine(Path.GetDirectoryName(d), "VSTPlugins");
                if (!Directory.Exists(vstDir)) return list;
                foreach (string name in new[] { "reacomp-standalone.dll", "reacomp_x64.dll", "reacomp.dll" })
                {
                    string full = Path.Combine(vstDir, name);
                    if (File.Exists(full)) { list.Add(full); break; }
                }
                foreach (string name in new[] { "loudmax64.dll", "loudmax.dll" })
                {
                    string full = Path.Combine(vstDir, name);
                    if (File.Exists(full)) { list.Add(full); break; }
                }
            }
            catch { }
            return list;
        }

        public static string RenderEapoConfig(IEnumerable<KeyValuePair<string, TunePreset>> deviceToPreset,
                                             string vstDllPath = null,
                                             List<string> freeVstChain = null,
                                             Dictionary<string, string> chainByDevice = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 由 AudioMon3tr 自动生成，请勿手改（改面板里改）");
            sb.AppendLine("# 每台设备一段 Device: 块，切设备时 APO 自己按设备名匹配，无需重载");
            sb.AppendLine();
            foreach (var kv in deviceToPreset)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                sb.AppendLine("# ---- " + kv.Key.Trim() + "  →  " + kv.Value.Name);
                sb.AppendLine("Device: " + DevicePattern(kv.Key.Trim()));
                // 这台设备走哪条链路（设备级覆盖优先，否则用全局）
                string chain = "";
                if (chainByDevice != null) chainByDevice.TryGetValue(kv.Key, out chain);
                if (string.IsNullOrEmpty(chain)) chain = chainByDevice == null ? "official" : "official";   // 兜底
                bool useOfficial = (chain == "official");

                if (useOfficial && !string.IsNullOrEmpty(vstDllPath) && File.Exists(vstDllPath))
                {
                    // 官方 DSP：效果量/EQ/音量均衡全部交给插件，原生滤镜就不要再加了
                    sb.AppendLine("VSTPlugin: Library \"" + vstDllPath + "\"");
                }
                else if (chain == "fxsound")
                {
                    // 外部 FxSound 链路：声音由 FxSound 处理，EAPO 必须放空，
                    // 否则 FxSound 输出到物理设备时又被 EAPO 处理一遍（双份 EQ）。
                    sb.AppendLine("# 外部 FxSound 链路：这里故意不做任何处理");
                }
                else
                {
                    // 原生 EQ（含清晰度高架、低架、环绕、平衡）
                    sb.Append(kv.Value.ToEapoLines());
                    // 免费 VST 近似：动态（ReaComp）+ 限幅（LoudMax）
                    if (chain == "freevst" && freeVstChain != null)
                        foreach (string dll in freeVstChain)
                            if (!string.IsNullOrEmpty(dll) && File.Exists(dll))
                                sb.AppendLine("VSTPlugin: Library \"" + dll + "\"");
                }
                sb.AppendLine();
            }
            sb.AppendLine("Device: all");
            sb.AppendLine("# 没有单独特配的设备保持原样（不处理）");
            return sb.ToString();
        }
    }
}
