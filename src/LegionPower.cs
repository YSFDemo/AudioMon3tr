using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace AudioMon3tr
{
    /// <summary>一个联想性能模式档位。</summary>
    public class LegionPowerMode
    {
        public int Value;
        public string Name;
        public string Desc;
        public override string ToString() { return Name + " (" + Value + ")"; }
    }

    /// <summary>
    /// 联想拯救者性能模式（Fn+Q 那套 thermal mode / smart fan mode）。
    ///
    /// 原理（详见 F:\DSH\nixiang\lenovo_fnq\FnQ_分析与工具说明.md）：
    ///   读：root\WMI → LENOVO_GAMEZONE_DATA 实例 → ExecMethod_("GetSmartFanMode") → 出参 Data
    ///   写：同上实例 → Methods_.Item("SetSmartFanMode").InParameters → Data=值 → ExecMethod_
    /// 这两个调用**必须管理员权限**（普通权限连枚举都返回"拒绝访问"），
    /// 本程序现在以管理员运行时启动（app.manifest = requireAdministrator + 登录计划任务），所以直接调。
    /// </summary>
    public static class LegionPower
    {
        public const string WmiNamespace = "root\\WMI";
        public const string WmiClass = "LENOVO_GAMEZONE_DATA";

        /// <summary>档位数值表（与 Legion Zone 前端一致）。</summary>
        public static readonly LegionPowerMode[] Modes =
        {
            new LegionPowerMode { Value = 1,   Name = "安静模式",   Desc = "最低功耗与风扇噪音" },
            new LegionPowerMode { Value = 2,   Name = "均衡模式",   Desc = "性能与噪音平衡" },
            new LegionPowerMode { Value = 3,   Name = "野兽模式",   Desc = "最高性能，风扇更激进" },
            new LegionPowerMode { Value = 224, Name = "超能模式",   Desc = "自定义超频档（部分机型）" },
            new LegionPowerMode { Value = 255, Name = "自定义模式", Desc = "需要先在 Legion Zone 里配置" },
        };

        public const int Unknown = -1;

        public static LegionPowerMode Find(int v)
        {
            foreach (var m in Modes) if (m.Value == v) return m;
            return null;
        }

        public static bool IsKnown(int v) { return Find(v) != null; }

        public static string NameOf(int v)
        {
            var m = Find(v);
            return m != null ? m.Name : ("未知模式(" + v + ")");
        }

        // ---------------------------------------------------------------- 权限判断
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass,
            out uint tokenInformation, uint tokenInformationLength, out uint returnLength);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        private const uint TOKEN_QUERY = 0x0008;
        private const int TokenElevation = 20;

        /// <summary>当前进程是不是管理员（提权）上下文。</summary>
        public static bool IsAdmin()
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out token)) return false;
                uint elevated;
                uint ret;
                if (!GetTokenInformation(token, TokenElevation, out elevated, 4, out ret)) return false;
                return elevated != 0;
            }
            catch { return false; }
            finally { if (token != IntPtr.Zero) try { CloseHandle(token); } catch { } }
        }

        // ---------------------------------------------------------------- WMI 存取
        private static dynamic OpenInstance(out string error)
        {
            error = "";
            Type t = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (t == null) { error = "系统里没有 WbemScripting.SWbemLocator（WMI 组件缺失）"; return null; }
            dynamic locator = Activator.CreateInstance(t);
            dynamic service = locator.ConnectServer(".", WmiNamespace);
            dynamic set = service.ExecQuery("SELECT * FROM " + WmiClass);
            foreach (dynamic inst in set)
            {
                if (inst != null) return inst;
            }
            error = "没找到 " + WmiClass + "（这台机器不是联想拯救者，或 Lenovo 的 WMI 组件没装/没起来）";
            return null;
        }

        /// <summary>读当前模式；失败时 error 里是原因（最常见：没有管理员权限）。</summary>
        public static int GetMode(out string error)
        {
            error = "";
            if (!IsAdmin())
            {
                error = "需要管理员权限才能读电源模式（本程序没能以管理员启动）";
                return Unknown;
            }
            try
            {
                dynamic inst = OpenInstance(out error);
                if (inst == null) return Unknown;
                dynamic r = inst.ExecMethod_("GetSmartFanMode");
                object v = r.Properties_.Item("Data").Value;
                return Convert.ToInt32(v);
            }
            catch (Exception ex)
            {
                error = FriendlyWmiError(ex);
                return Unknown;
            }
        }

        /// <summary>切模式。成功返回 true，actualMode 是设备回读到的真实值（255 可能被映射成 224）。</summary>
        public static bool SetMode(int mode, out int actualMode, out string error)
        {
            actualMode = Unknown;
            error = "";
            if (!IsAdmin())
            {
                error = "需要管理员权限才能切换电源模式（本程序没能以管理员启动）";
                return false;
            }
            if (!IsKnown(mode))
            {
                error = "未知的模式值: " + mode;
                return false;
            }
            try
            {
                dynamic inst = OpenInstance(out error);
                if (inst == null) return false;
                dynamic m = inst.Methods_.Item("SetSmartFanMode");
                dynamic inParams = m.InParameters.SpawnInstance_();
                inParams.Properties_.Item("Data").Value = mode;
                inst.ExecMethod_("SetSmartFanMode", inParams);

                // 写后回读，确认真的生效（自定义档可能被固件映射成 224，绝不假装成功）
                dynamic r = inst.ExecMethod_("GetSmartFanMode");
                actualMode = Convert.ToInt32(r.Properties_.Item("Data").Value);
                return true;
            }
            catch (Exception ex)
            {
                error = FriendlyWmiError(ex);
                return false;
            }
        }

        /// <summary>读 CPU / GPU 温度（拿不到就返回 null）。</summary>
        public static int? GetTemp(bool cpu, out string error)
        {
            error = "";
            try
            {
                dynamic inst = OpenInstance(out error);
                if (inst == null) return null;
                dynamic r = inst.ExecMethod_(cpu ? "GetCPUTemp" : "GetGPUTemp");
                return Convert.ToInt32(r.Properties_.Item("Data").Value);
            }
            catch (Exception ex) { error = FriendlyWmiError(ex); return null; }
        }

        private static string FriendlyWmiError(Exception ex)
        {
            string s = ex.Message ?? "";
            if (s.IndexOf("拒绝访问", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Access is denied", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("0x80070005", StringComparison.OrdinalIgnoreCase) >= 0)
                return "拒绝访问：需要管理员权限（当前进程不是管理员）";
            return ex.GetType().Name + ": " + s;
        }

        /// <summary>循环顺序里的下一个值（wrap）。</summary>
        public static int NextInCycle(int current, IList<int> order)
        {
            if (order == null || order.Count == 0) return Unknown;
            int idx = -1;
            for (int i = 0; i < order.Count; i++) if (order[i] == current) { idx = i; break; }
            if (idx < 0) return order[0];              // 当前不在循环表里 → 从第一个开始
            return order[(idx + 1) % order.Count];
        }

        /// <summary>解析 "1,2,3" 这种循环顺序（过滤掉不认识的档位，去重）。</summary>
        public static List<int> ParseCycle(string text)
        {
            var list = new List<int>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string part in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int v;
                if (!int.TryParse(part.Trim(), out v)) continue;
                if (!IsKnown(v)) continue;
                if (list.Contains(v)) continue;
                list.Add(v);
            }
            return list;
        }

        public static string FormatCycle(IList<int> order)
        {
            if (order == null) return "";
            var sb = new StringBuilder();
            foreach (int v in order)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(v);
            }
            return sb.ToString();
        }

        /// <summary>解析 "1=^!1;3=^!3" 这种"每个档位一个热键"的配置。</summary>
        public static Dictionary<int, string> ParseModeHotkeys(string text)
        {
            var map = new Dictionary<int, string>();
            if (string.IsNullOrEmpty(text)) return map;
            foreach (string part in text.Split(new[] { ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                int v;
                if (!int.TryParse(part.Substring(0, eq).Trim(), out v)) continue;
                if (!IsKnown(v)) continue;
                map[v] = part.Substring(eq + 1).Trim();
            }
            return map;
        }

        public static string FormatModeHotkeys(Dictionary<int, string> map)
        {
            if (map == null) return "";
            var sb = new StringBuilder();
            foreach (var kv in map)
            {
                if (string.IsNullOrEmpty(kv.Value)) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }

        /// <summary>一句话摘要（给界面/CLI 用）。</summary>
        public static string Probe()
        {
            var sb = new StringBuilder();
            sb.AppendLine("联想性能模式（LENOVO_GAMEZONE_DATA）");
            sb.AppendLine("  管理员: " + (IsAdmin() ? "是" : "否"));
            string err;
            var c = GetMode(out err);
            if (c == Unknown) sb.AppendLine("  当前模式: 读取失败 → " + err);
            else sb.AppendLine("  当前模式: " + NameOf(c) + " (" + c + ")");
            var cpu = GetTemp(true, out err); if (cpu.HasValue) sb.AppendLine("  CPU 温度: " + cpu.Value + "°C");
            var gpu = GetTemp(false, out err); if (gpu.HasValue) sb.AppendLine("  GPU 温度: " + gpu.Value + "°C");
            sb.Append("  档位: ");
            foreach (var m in Modes) sb.Append(m.Name).Append('(').Append(m.Value).Append(") ");
            return sb.ToString().TrimEnd();
        }
    }
}
