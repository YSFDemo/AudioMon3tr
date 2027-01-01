using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AudioMon3tr
{
    /// <summary>一条"游戏跟随"配置：游戏启动时套用，退出时回退。</summary>
    public class GameProfile
    {
        public string Name = "";        // 显示名
        public string Exe = "";         // exe 完整路径（或只写进程名，如 cs2.exe）
        public string FxPreset = "";    // 要套用的 FxSound 预设
        public string Device = "";      // 可选：切到这个输出设备（空=保持当前）
        public string Mic = "";         // 可选：切到这个麦克风（空=保持当前）
        public string FxPower = "";     // "" 不动 / "on" 开 / "off" 关
        public bool Enabled = true;
        public bool FocusRevert = false;   // 切出游戏窗口时也回退（切回来再套用）
        public string OnlyDevice = "";      // 仅当当前输出设备是这一台时才生效（空=任意设备）

        /// <summary>用来和进程名比对的名字（cs2.exe）。</summary>
        public string ProcessName
        {
            get
            {
                string f = Exe ?? "";
                int i = Math.Max(f.LastIndexOf('\\'), f.LastIndexOf('/'));
                if (i >= 0) f = f.Substring(i + 1);
                return f.Trim();
            }
        }

        public GameProfile Clone()
        {
            return new GameProfile
            {
                Name = Name, Exe = Exe, FxPreset = FxPreset,
                Device = Device, Mic = Mic, FxPower = FxPower, Enabled = Enabled,
                FocusRevert = FocusRevert, OnlyDevice = OnlyDevice
            };
        }

        public string Summary()
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(FxPreset)) sb.Append("预设 " + FxPreset);
            if (FxPower == "on") sb.Append(sb.Length > 0 ? " + 开FxSound" : "开 FxSound");
            else if (FxPower == "off") sb.Append(sb.Length > 0 ? " + 关FxSound" : "关 FxSound");
            if (!string.IsNullOrEmpty(Device)) sb.Append(sb.Length > 0 ? " / " : "").Append("输出 " + Device);
            if (!string.IsNullOrEmpty(Mic)) sb.Append(sb.Length > 0 ? " / " : "").Append("麦克风 " + Mic);
            if (FocusRevert) sb.Append(sb.Length > 0 ? " / " : "").Append("切出即回退");
            if (!string.IsNullOrEmpty(OnlyDevice)) sb.Append(sb.Length > 0 ? " / " : "").Append("仅当 " + OnlyDevice);
            return sb.Length == 0 ? "（没有配置动作）" : sb.ToString();
        }
    }

    /// <summary>游戏列表的读写：程序旁边的 games.txt（制表符分隔）。</summary>
    public static class GameConfig
    {
        public static readonly string[] Header =
        {
            "# 游戏跟随配置   (制表符分隔, 可用记事本改)",
            "# 格式: 名称<TAB>进程或exe路径<TAB>FxSound预设<TAB>输出设备<TAB>麦克风<TAB>FxSound电源<TAB>启用",
            "#   FxSound电源: 空=不动 / on=打开 / off=关闭",
            "#   输出设备 / 麦克风: 空=保持当前；填了就按名字匹配（程序里的下拉选出来的就是准的）",
            "#   最后一列 focusRevert: 1=切出游戏窗口就回退、切回来再套用；0=只在游戏退出时回退",
            "# 规则: 游戏启动 → 套用这份配置；游戏退出 → 恢复到启动前的状态"
        };

        public static void Load(string path, List<GameProfile> into)
        {
            into.Clear();
            if (!File.Exists(path)) return;
            foreach (string raw in Config.ReadTextAuto(path).Split('\n'))
            {
                string line = raw.TrimEnd('\r').Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string[] f = line.Split('\t');
                if (f.Length < 2) continue;
                var g = new GameProfile
                {
                    Name = f[0].Trim(),
                    Exe = f[1].Trim(),
                    FxPreset = f.Length > 2 ? f[2].Trim() : "",
                    Device = f.Length > 3 ? f[3].Trim() : "",
                    Mic = f.Length > 4 ? f[4].Trim() : "",
                    FxPower = f.Length > 5 ? f[5].Trim().ToLowerInvariant() : "",
                    Enabled = !(f.Length > 6 && f[6].Trim() == "0"),
                    FocusRevert = f.Length > 7 && f[7].Trim() == "1",
                    OnlyDevice = f.Length > 8 ? f[8].Trim() : ""
                };
                if (g.FxPower != "on" && g.FxPower != "off") g.FxPower = "";
                if (g.Name.Length == 0) g.Name = g.ProcessName;
                if (g.ProcessName.Length == 0) continue;
                into.Add(g);
            }
        }

        public static void Save(string path, List<GameProfile> items)
        {
            var sb = new StringBuilder();
            foreach (string h in Header) sb.Append(h).Append("\r\n");
            foreach (var g in items)
            {
                sb.Append(Clean(g.Name)).Append('\t')
                  .Append(Clean(g.Exe)).Append('\t')
                  .Append(Clean(g.FxPreset)).Append('\t')
                  .Append(Clean(g.Device)).Append('\t')
                  .Append(Clean(g.Mic)).Append('\t')
                  .Append(g.FxPower).Append('\t')
                  .Append(g.Enabled ? "1" : "0").Append('\t')
                  .Append(g.FocusRevert ? "1" : "0").Append('\t')
                  .Append(Clean(g.OnlyDevice)).Append("\r\n");
            }
            Config.WriteText(path, sb.ToString());
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}
