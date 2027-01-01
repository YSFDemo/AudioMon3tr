using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AudioMon3tr
{
    public class HotkeySpec
    {
        public bool Ok;
        public uint Modifiers;
        public uint Vk;
        public string Pretty = "";
        public string Error = "";
    }

    /// <summary>把 " ^F2 / ^!PgDn / Ctrl+Alt+Q " 这类写法解析成 RegisterHotKey 需要的键码。</summary>
    public static class HotkeyUtil
    {
        public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_WIN = 0x0008, MOD_NOREPEAT = 0x4000;

        private static readonly Dictionary<string, uint> Names = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            {"BACKSPACE",0x08},{"BS",0x08},{"TAB",0x09},{"CLEAR",0x0C},{"ENTER",0x0D},{"RETURN",0x0D},
            {"SHIFT",0x10},{"CTRL",0x11},{"CONTROL",0x11},{"ALT",0x12},{"PAUSE",0x13},{"BREAK",0x13},
            {"CAPSLOCK",0x14},{"ESC",0x1B},{"ESCAPE",0x1B},{"SPACE",0x20},{"SPACEBAR",0x20},
            {"PAGEUP",0x21},{"PGUP",0x21},{"PRIOR",0x21},{"PAGEDOWN",0x22},{"PGDN",0x22},{"NEXT",0x22},
            {"END",0x23},{"HOME",0x24},{"LEFT",0x25},{"UP",0x26},{"RIGHT",0x27},{"DOWN",0x28},
            {"SELECT",0x29},{"PRINT",0x2A},{"EXECUTE",0x2B},{"PRINTSCREEN",0x2C},{"PRTSC",0x2C},{"SNAPSHOT",0x2C},
            {"INSERT",0x2D},{"INS",0x2D},{"DELETE",0x2E},{"DEL",0x2E},{"HELP",0x2F},
            {"LWIN",0x5B},{"RWIN",0x5C},{"APPS",0x5D},{"MENU",0x5D},
            {"NUMPAD0",0x60},{"NUMPAD1",0x61},{"NUMPAD2",0x62},{"NUMPAD3",0x63},{"NUMPAD4",0x64},
            {"NUMPAD5",0x65},{"NUMPAD6",0x66},{"NUMPAD7",0x67},{"NUMPAD8",0x68},{"NUMPAD9",0x69},
            {"MULTIPLY",0x6A},{"ADD",0x6B},{"SEPARATOR",0x6C},{"SUBTRACT",0x6D},{"DECIMAL",0x6E},{"DIVIDE",0x6F},
            {"NUMLOCK",0x90},{"SCROLLLOCK",0x91},
            {"BROWSER_BACK",0xA6},{"BROWSER_FORWARD",0xA7},{"BROWSER_REFRESH",0xA8},{"BROWSER_STOP",0xA9},
            {"BROWSER_SEARCH",0xAA},{"BROWSER_FAVORITES",0xAB},{"BROWSER_HOME",0xAC},
            {"VOLUME_MUTE",0xAD},{"VOLUME_DOWN",0xAE},{"VOLUME_UP",0xAF},
            {"MEDIA_NEXT",0xB0},{"MEDIA_PREV",0xB1},{"MEDIA_STOP",0xB2},{"MEDIA_PLAY_PAUSE",0xB3},{"MEDIA_PLAYPAUSE",0xB3},
            {"LAUNCH_MAIL",0xB4},{"LAUNCH_MEDIA",0xB5},{"LAUNCH_APP1",0xB6},{"LAUNCH_APP2",0xB7},
            {"OEM_1",0xBA},{"OEM_PLUS",0xBB},{"OEM_COMMA",0xBC},{"OEM_MINUS",0xBD},{"OEM_PERIOD",0xBE},
            {"OEM_2",0xBF},{"OEM_3",0xC0},{"OEM_4",0xDB},{"OEM_5",0xDC},{"OEM_6",0xDD},{"OEM_7",0xDE},{"OEM_8",0xDF},
            {"`",0xC0},{"-",0xBD},{"=",0xBB},{"[",0xDB},{"]",0xDD},{"\\",0xDC},{";",0xBA},{"'",0xDE},
            {",",0xBC},{".",0xBE},{"/",0xBF}
        };

        private static readonly Dictionary<uint, string> PrettyNames = new Dictionary<uint, string>();

        static HotkeyUtil()
        {
            for (int i = 1; i <= 24; i++) Names["F" + i] = (uint)(0x6F + i);
            for (char c = 'A'; c <= 'Z'; c++) Names[c.ToString()] = c;
            for (char c = '0'; c <= '9'; c++) Names[c.ToString()] = c;
            PrettyNames[0x21] = "PgUp"; PrettyNames[0x22] = "PgDn"; PrettyNames[0x23] = "End"; PrettyNames[0x24] = "Home";
            PrettyNames[0x25] = "Left"; PrettyNames[0x26] = "Up"; PrettyNames[0x27] = "Right"; PrettyNames[0x28] = "Down";
            PrettyNames[0x2D] = "Insert"; PrettyNames[0x2E] = "Delete"; PrettyNames[0x20] = "Space";
            PrettyNames[0x0D] = "Enter"; PrettyNames[0x1B] = "Esc"; PrettyNames[0x08] = "Backspace"; PrettyNames[0x09] = "Tab";
            PrettyNames[0x13] = "Pause"; PrettyNames[0x2C] = "PrintScreen"; PrettyNames[0x90] = "NumLock"; PrettyNames[0x14] = "CapsLock";
            // OEM 符号键（中文键盘上那一排：` · - = [ ] \ ; ' , . /）——不做映射的话录制按钮抓不到
            PrettyNames[0xC0] = "`"; PrettyNames[0xBD] = "-"; PrettyNames[0xBB] = "=";
            PrettyNames[0xDB] = "["; PrettyNames[0xDD] = "]"; PrettyNames[0xDC] = "\\";
            PrettyNames[0xBA] = ";"; PrettyNames[0xDE] = "'";
            PrettyNames[0xBC] = ","; PrettyNames[0xBE] = "."; PrettyNames[0xBF] = "/";
            for (int i = 1; i <= 24; i++) PrettyNames[(uint)(0x6F + i)] = "F" + i;
        }

        public static List<string> KnownKeyNames()
        {
            var list = new List<string>();
            for (int i = 1; i <= 12; i++) list.Add("F" + i);
            list.AddRange(new[] { "PgUp", "PgDn", "Home", "End", "Insert", "Delete", "Space", "Enter", "Esc", "Tab", "Left", "Right", "Up", "Down" });
            for (char c = 'A'; c <= 'Z'; c++) list.Add(c.ToString());
            for (char c = '0'; c <= '9'; c++) list.Add(c.ToString());
            return list;
        }

        public static HotkeySpec Parse(string text)
        {
            var spec = new HotkeySpec();
            if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
            {
                spec.Error = "热键为空";
                return spec;
            }
            string s = text.Trim();
            uint mods = 0;
            string key = "";

            bool longForm = (s.IndexOf("ctrl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             s.IndexOf("alt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             s.IndexOf("shift", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             s.IndexOf("win", StringComparison.OrdinalIgnoreCase) >= 0) && s.IndexOf('+') >= 0;

            if (longForm)
            {
                string[] parts = s.Split('+');
                for (int i = 0; i < parts.Length; i++)
                {
                    string p = parts[i].Trim();
                    if (p.Length == 0) continue;
                    if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase)) mods |= MOD_CONTROL;
                    else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) mods |= MOD_ALT;
                    else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods |= MOD_SHIFT;
                    else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase) || p.Equals("Windows", StringComparison.OrdinalIgnoreCase)) mods |= MOD_WIN;
                    else if (i == parts.Length - 1) key = p;
                    else { spec.Error = "无法识别的修饰键: " + p; return spec; }
                }
            }
            else
            {
                int i = 0;
                while (i < s.Length && (s[i] == '^' || s[i] == '!' || s[i] == '+' || s[i] == '#'))
                {
                    if (s[i] == '^') mods |= MOD_CONTROL;
                    else if (s[i] == '!') mods |= MOD_ALT;
                    else if (s[i] == '+') mods |= MOD_SHIFT;
                    else if (s[i] == '#') mods |= MOD_WIN;
                    i++;
                }
                key = s.Substring(i).Trim();
            }

            if (key.Length == 0) { spec.Error = "缺少主键（例如 ^F2 的 F2）"; return spec; }
            if (key.Length == 1 && char.IsLetter(key[0])) key = key.ToUpperInvariant();

            uint vk;
            if (!Names.TryGetValue(key, out vk))
            {
                spec.Error = "不认识的键名: " + key;
                return spec;
            }
            if (vk == 0x10 || vk == 0x11 || vk == 0x12)
            {
                spec.Error = "主键不能是单独的修饰键";
                return spec;
            }

            spec.Ok = true;
            spec.Modifiers = mods;
            spec.Vk = vk;
            spec.Pretty = Pretty(mods, vk);
            return spec;
        }

        public static string Pretty(uint mods, uint vk)
        {
            var sb = new StringBuilder();
            if ((mods & MOD_CONTROL) != 0) sb.Append("Ctrl+");
            if ((mods & MOD_ALT) != 0) sb.Append("Alt+");
            if ((mods & MOD_SHIFT) != 0) sb.Append("Shift+");
            if ((mods & MOD_WIN) != 0) sb.Append("Win+");
            string n;
            if (!PrettyNames.TryGetValue(vk, out n))
            {
                if (vk >= 0x41 && vk <= 0x5A) n = ((char)vk).ToString();
                else if (vk >= 0x30 && vk <= 0x39) n = ((char)vk).ToString();
                else if (vk >= 0x60 && vk <= 0x69) n = "Num" + (vk - 0x60);
                else if (vk >= 0x70 && vk <= 0x87) n = "F" + (vk - 0x6F);
                else n = "VK" + vk.ToString("X2");
            }
            return sb.Append(n).ToString();
        }

        /// <summary>从 WinForms 的按键事件生成配置文本（录制热键用）。</summary>
        public static string FromKeyEvent(Keys keyData)
        {
            uint mods = 0;
            if ((keyData & Keys.Control) != 0) mods |= MOD_CONTROL;
            if ((keyData & Keys.Alt) != 0) mods |= MOD_ALT;
            if ((keyData & Keys.Shift) != 0) mods |= MOD_SHIFT;
            Keys k = keyData & Keys.KeyCode;
            uint vk = (uint)k;
            if (vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x5B || vk == 0x5C) return "";
            var sb = new StringBuilder();
            if ((mods & MOD_CONTROL) != 0) sb.Append('^');
            if ((mods & MOD_ALT) != 0) sb.Append('!');
            if ((mods & MOD_SHIFT) != 0) sb.Append('+');
            if ((keyData & Keys.KeyCode) != 0 && (NativeMods(keyData) & MOD_WIN) != 0) sb.Append('#');
            string name;
            if (!PrettyNames.TryGetValue(vk, out name))
            {
                if (vk >= 0x41 && vk <= 0x5A) name = ((char)vk).ToString();
                else if (vk >= 0x30 && vk <= 0x39) name = ((char)vk).ToString();
                else if (vk >= 0x70 && vk <= 0x87) name = "F" + (vk - 0x6F);
                else name = null;
            }
            if (name == null) return "";
            return sb.Append(name).ToString();
        }

        private static uint NativeMods(Keys keyData)
        {
            // Win 键不通过 Keys 枚举暴露，录制时忽略
            return 0;
        }
    }

    /// <summary>全局热键注册器（用一个隐藏窗口接收 WM_HOTKEY）。</summary>
    public class HotkeyManager : NativeWindow, IDisposable
    {
        private const int WM_HOTKEY = 0x0312;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly Dictionary<int, Action> _actions = new Dictionary<int, Action>();
        private readonly Dictionary<int, string> _texts = new Dictionary<int, string>();
        private int _nextId = 1;
        private bool _created;

        public HotkeyManager()
        {
            var cp = new CreateParams
            {
                Caption = "AudioMon3tr.MessageWindow",
                X = 0, Y = 0, Width = 0, Height = 0,
                Style = 0
            };
            CreateHandle(cp);
            _created = true;
        }

        public bool Register(string text, Action callback, out string error)
        {
            error = "";
            var spec = HotkeyUtil.Parse(text);
            if (!spec.Ok) { error = spec.Error; return false; }
            int id = _nextId++;
            if (!RegisterHotKey(Handle, id, spec.Modifiers | HotkeyUtil.MOD_NOREPEAT, spec.Vk))
            {
                int err = Marshal.GetLastWin32Error();
                error = err == 1409 ? "热键已被其它程序占用（旧的 hotkeys.exe 是否还在运行？）"
                                    : "注册失败 (Win32 错误 " + err + ")";
                return false;
            }
            _actions[id] = callback;
            _texts[id] = text;
            return true;
        }

        /// <summary>已成功挂上的热键清单（诊断 1409 时用：到底是谁占了这个组合）。</summary>
        public string Dump()
        {
            var sb = new StringBuilder();
            foreach (var kv in _texts)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }

        public void UnregisterAll()
        {
            if (!_created) return;
            foreach (int id in new List<int>(_actions.Keys))
            {
                try { UnregisterHotKey(Handle, id); } catch { }
            }
            _actions.Clear();
            _texts.Clear();
            _nextId = 1;
        }

        /// <summary>
        /// 诊断用：在**独立的隐藏窗口**上试挂一下再立刻卸掉，返回 "ok" 或 "1409" 之类的错误码。
        /// 用途：某个组合挂不上时，判断是"这个组合被占了"还是"整个进程都挂不上"。
        /// </summary>
        public static string Probe(string text)
        {
            try
            {
                var spec = HotkeyUtil.Parse(text);
                if (!spec.Ok) return "parse:" + spec.Error;
                var mgr = new HotkeyManager();
                int id = 90000 + new Random().Next(1000);
                bool ok = RegisterHotKey(mgr.Handle, id, spec.Modifiers | HotkeyUtil.MOD_NOREPEAT, spec.Vk);
                int err = ok ? 0 : Marshal.GetLastWin32Error();
                if (ok) UnregisterHotKey(mgr.Handle, id);
                mgr.DestroyHandle();
                return ok ? "ok" : err.ToString();
            }
            catch (Exception ex) { return "ex:" + ex.Message; }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                Action act;
                if (_actions.TryGetValue(id, out act) && act != null)
                {
                    try { act(); } catch { }
                }
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            UnregisterAll();
            try { if (_created) DestroyHandle(); } catch { }
            _created = false;
        }
    }
}
