using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace AudioMon3tr
{
    /// <summary>
    /// OBS Studio 的 obs-websocket (v5) 客户端。
    ///
    /// 为什么用它而不是模拟按键：OBS 的全局热键走的是它自己的注册机制，
    /// 我们合成按键不一定会触发（而且会跟 OBS 自己的 Alt+F9 绑定打架）。
    /// WebSocket 是 OBS 28+ 内置的官方控制接口，能查状态、能开始/暂停/停止、
    /// 还能问出录制目录，全程不需要 OBS 在前台。
    ///
    /// 连接是懒加载的：第一次用的时候连，断了下次自动重连。
    /// </summary>
    public static class ObsClient
    {
        public static string Host = "127.0.0.1";
        public static int Port = 4455;
        /// <summary>为空时自动从 OBS 的 obs-websocket 配置里读。</summary>
        public static string Password = "";

        public static string LastError = "";
        /// <summary>最近一次请求的原始响应（诊断用）。</summary>
        public static string LastResponseJson = "";

        /// <summary>录制状态变化时回调：(说明文字, 是否正在录制)。在后台线程触发。</summary>
        public static event Action<string, bool> StateChanged;

        private static ClientWebSocket _ws;
        private static CancellationTokenSource _cts;
        private static readonly object _lock = new object();
        private static readonly Dictionary<string, TaskCompletionSource<JsonElement>> _pending =
            new Dictionary<string, TaskCompletionSource<JsonElement>>();
        private static int _reqId;
        private static volatile bool _identified;

        public static bool Connected
        {
            get { return _ws != null && _ws.State == WebSocketState.Open && _identified; }
        }

        // ---------------- 密码 ----------------
        /// <summary>从 OBS 自己的配置文件里读 WebSocket 密码（省得用户手填）。</summary>
        public static string ReadPasswordFromObsConfig()
        {
            try
            {
                string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                        "obs-studio", "plugin_config", "obs-websocket", "config.json");
                if (!File.Exists(p)) return "";
                using (var doc = JsonDocument.Parse(File.ReadAllText(p)))
                {
                    JsonElement e;
                    if (doc.RootElement.TryGetProperty("server_password", out e) && e.ValueKind == JsonValueKind.String)
                        return e.GetString() ?? "";
                }
            }
            catch { }
            return "";
        }

        /// <summary>OBS 的 obs-websocket 服务器有没有开（读配置文件判断，不必连接）。</summary>
        public static bool ServerEnabledInConfig
        {
            get
            {
                try
                {
                    string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                            "obs-studio", "plugin_config", "obs-websocket", "config.json");
                    if (!File.Exists(p)) return false;
                    using (var doc = JsonDocument.Parse(File.ReadAllText(p)))
                    {
                        JsonElement e;
                        if (doc.RootElement.TryGetProperty("server_enabled", out e) && e.ValueKind == JsonValueKind.True)
                            return true;
                        if (doc.RootElement.TryGetProperty("server_enabled", out e) && e.ValueKind == JsonValueKind.String)
                            return e.GetString() == "true";
                    }
                }
                catch { }
                return false;
            }
        }

        // ---------------- 连接 ----------------
        public static bool EnsureConnected()
        {
            lock (_lock)
            {
                if (Connected) return true;
                try
                {
                    if (string.IsNullOrEmpty(Password)) Password = ReadPasswordFromObsConfig();
                    if (_ws != null) { try { _ws.Dispose(); } catch { } _ws = null; }
                    _identified = false;
                    _cts = new CancellationTokenSource();
                    _ws = new ClientWebSocket();
                    var uri = new Uri("ws://" + Host + ":" + Port);
                    if (!_ws.ConnectAsync(uri, _cts.Token).Wait(4000))
                    {
                        LastError = "连接 OBS 超时（WebSocket 服务器开了吗？）";
                        return false;
                    }
                    Task.Run(() => ReceiveLoop(_ws, _cts.Token));

                    // 等 Identify 完成（最多 3 秒）
                    for (int i = 0; i < 60 && !_identified; i++) Thread.Sleep(50);
                    if (!_identified)
                    {
                        LastError = string.IsNullOrEmpty(LastError) ? "OBS 握手超时" : LastError;
                        return false;
                    }
                    LastError = "";
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = "连不上 OBS：" + (ex.InnerException != null ? ex.InnerException.Message : ex.Message);
                    return false;
                }
            }
        }

        private static async Task ReceiveLoop(ClientWebSocket ws, CancellationToken ct)
        {
            var buf = new byte[16384];
            var acc = new MemoryStream();
            try
            {
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    acc.Write(buf, 0, res.Count);
                    if (!res.EndOfMessage) continue;
                    string text = Encoding.UTF8.GetString(acc.ToArray());
                    acc.SetLength(0);
                    if (text.Length > 0) HandleMessage(text);
                }
            }
            catch { }
            finally
            {
                _identified = false;
                try { ws.Dispose(); } catch { }
            }
        }

        private static void HandleMessage(string text)
        {
            try
            {
                using (var doc = JsonDocument.Parse(text))
                {
                    var root = doc.RootElement;
                    int op = root.GetProperty("op").GetInt32();
                    JsonElement d = root.TryGetProperty("d", out var dd) ? dd : default(JsonElement);

                    if (op == 0)          // Hello
                    {
                        SendIdentify(d);
                    }
                    else if (op == 2)     // Identified
                    {
                        _identified = true;
                    }
                    else if (op == 7)     // RequestResponse
                    {
                        LastResponseJson = text;
                        string rid = d.TryGetProperty("requestId", out var r) ? r.GetString() : "";
                        if (!string.IsNullOrEmpty(rid))
                        {
                            TaskCompletionSource<JsonElement> tcs;
                            lock (_pending)
                            {
                                if (_pending.TryGetValue(rid, out tcs)) _pending.Remove(rid);
                                else tcs = null;
                            }
                            if (tcs != null)
                            {
                                // 注意：d 属于上面 using 的 JsonDocument，出作用域就被释放。
                                // 必须 Clone 一份独立的副本交给等待方，否则抛
                                // "Cannot access a disposed object. Object name: 'JsonDocument'"
                                JsonElement snapshot;
                                try { snapshot = d.Clone(); } catch { snapshot = default(JsonElement); }
                                try { tcs.SetResult(snapshot); } catch { }
                            }
                        }
                    }
                    else if (op == 5)     // Event
                    {
                        string ev = d.TryGetProperty("eventType", out var e) ? e.GetString() : "";
                        if (ev == "RecordStateChanged")
                        {
                            JsonElement ed = d.TryGetProperty("eventData", out var x) ? x : default(JsonElement);
                            bool active = false;
                            string state = "";
                            try
                            {
                                if (ed.TryGetProperty("outputActive", out var a)) active = a.GetBoolean();
                                if (ed.TryGetProperty("outputState", out var s)) state = s.GetString() ?? "";
                            }
                            catch { }
                            string desc;
                            if (state.IndexOf("PAUSED", StringComparison.OrdinalIgnoreCase) >= 0) desc = "OBS 录制已暂停";
                            else if (state.IndexOf("RESUMED", StringComparison.OrdinalIgnoreCase) >= 0) desc = "OBS 继续录制";
                            else if (active) desc = "OBS 开始录制";
                            else desc = "OBS 停止录制";
                            try { StateChanged?.Invoke(desc, active); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private static void SendIdentify(JsonElement hello)
        {
            var sb = new StringBuilder();
            sb.Append("{\"op\":1,\"d\":{\"rpcVersion\":1,\"eventSubscriptions\":2047");
            try
            {
                if (hello.TryGetProperty("authentication", out var auth))
                {
                    string challenge = auth.GetProperty("challenge").GetString() ?? "";
                    string salt = auth.GetProperty("salt").GetString() ?? "";
                    string pw = Password ?? "";
                    string secret = Sha256B64(pw + salt);
                    string answer = Sha256B64(secret + challenge);
                    sb.Append(",\"authentication\":\"").Append(answer).Append('"');
                }
            }
            catch { }
            sb.Append("}}");
            SendRaw(sb.ToString());
        }

        private static string Sha256B64(string s)
        {
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(s)));
        }

        private static void SendRaw(string json)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(json);
                _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, _cts.Token).Wait(3000);
            }
            catch (Exception ex) { LastError = "发送失败：" + ex.Message; }
        }

        // ---------------- 请求 ----------------
        /// <summary>发一个 OBS 请求；成功返回 responseData，失败返回 null（LastError 里有原因）。</summary>
        public static JsonElement? Request(string requestType, string requestDataJson = null, int timeoutMs = 3000)
        {
            if (!EnsureConnected()) return null;
            string rid = "r" + Interlocked.Increment(ref _reqId);
            var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_pending) { _pending[rid] = tcs; }

            var sb = new StringBuilder();
            sb.Append("{\"op\":6,\"d\":{\"requestType\":\"").Append(requestType)
              .Append("\",\"requestId\":\"").Append(rid).Append('"');
            if (!string.IsNullOrEmpty(requestDataJson))
                sb.Append(",\"requestData\":").Append(requestDataJson);
            sb.Append("}}");
            SendRaw(sb.ToString());

            if (!tcs.Task.Wait(timeoutMs))
            {
                lock (_pending) { _pending.Remove(rid); }
                LastError = "OBS 没有响应（" + requestType + "）";
                return null;
            }

            var resp = tcs.Task.Result;
            try
            {
                if (resp.TryGetProperty("requestStatus", out var st))
                {
                    bool ok = st.TryGetProperty("result", out var r) && r.GetBoolean();
                    if (!ok)
                    {
                        string comment = st.TryGetProperty("comment", out var c) ? c.GetString() : "";
                        LastError = requestType + " 失败" + (string.IsNullOrEmpty(comment) ? "" : "：" + comment);
                        return null;
                    }
                }
                JsonElement data;
                if (resp.TryGetProperty("responseData", out data)) return data;
                return default(JsonElement);
            }
            catch (Exception ex) { LastError = "解析 OBS 响应失败：" + ex.Message; return null; }
        }


        // ---------------- 找 OBS / 启动它 ----------------
        /// <summary>OBS 是否在运行。</summary>
        public static bool IsObsRunning()
        {
            try { return Process.GetProcessesByName("obs64").Length > 0 || Process.GetProcessesByName("obs32").Length > 0; }
            catch { return false; }
        }

        /// <summary>正在运行的 OBS 的 exe 路径（拿不到就返回空）。</summary>
        public static string RunningObsPath()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("obs64"))
                {
                    try { if (!string.IsNullOrEmpty(p.MainModule.FileName)) return p.MainModule.FileName; } catch { }
                }
            }
            catch { }
            return "";
        }

        /// <summary>找 obs64.exe：先看运行中的进程，再查 Steam 库和常见安装位置。</summary>
        public static string FindObsExe()
        {
            string run = RunningObsPath();
            if (!string.IsNullOrEmpty(run) && File.Exists(run)) return run;

            var cands = new List<string>();
            // Steam 库（libraryfolders.vdf 里列着所有库路径）
            try
            {
                foreach (string steam in new[] { @"C:\Program Files (x86)\Steam", @"D:\Steam", @"E:\Steam", @"F:\Steam", @"F:\steam", @"G:\Steam" })
                {
                    string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                    if (!File.Exists(vdf)) continue;
                    foreach (string line in File.ReadAllLines(vdf))
                    {
                        int i = line.IndexOf("\"path\"", StringComparison.OrdinalIgnoreCase);
                        if (i < 0) continue;
                        int q1 = line.IndexOf('"', i + 6);
                        int q2 = q1 >= 0 ? line.IndexOf('"', q1 + 1) : -1;
                        if (q1 < 0 || q2 < 0) continue;
                        string lib = line.Substring(q1 + 1, q2 - q1 - 1).Replace(@"\\", @"\");
                        cands.Add(Path.Combine(lib, "steamapps", "common", "OBS Studio", "bin", "64bit", "obs64.exe"));
                    }
                }
            }
            catch { }
            cands.Add(@"C:\Program Files\obs-studioin4bit\obs64.exe");
            cands.Add(@"C:\Program Files (x86)\obs-studioin4bit\obs64.exe");

            foreach (string c in cands) { try { if (File.Exists(c)) return c; } catch { } }
            return "";
        }

        /// <summary>启动 OBS（最小化到托盘），返回错误说明或 null。</summary>
        public static string LaunchObs()
        {
            string exe = FindObsExe();
            if (string.IsNullOrEmpty(exe)) return "没找到 obs64.exe（OBS 装在哪？）";
            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = true,
                    Arguments = "--minimize-to-tray"
                };
                Process.Start(psi);
                return null;
            }
            catch (Exception ex) { return "启动 OBS 失败：" + ex.Message; }
        }

        // ---------------- 常用操作 ----------------
        public class RecordStatus
        {
            public bool Active;
            public bool Paused;
            public string State = "";
        }

        public static RecordStatus GetRecordStatus()
        {
            var d = Request("GetRecordStatus");
            var st = new RecordStatus();
            if (d == null) return null;
            try
            {
                var e = d.Value;
                if (e.TryGetProperty("outputActive", out var a)) st.Active = a.GetBoolean();
                if (e.TryGetProperty("outputPaused", out var p)) st.Paused = p.GetBoolean();
                if (e.TryGetProperty("outputState", out var s)) st.State = s.GetString() ?? "";
            }
            catch { }
            return st;
        }

        public static bool StartRecord() { LastError = ""; return Request("StartRecord") != null; }
        public static bool StopRecord() { LastError = ""; return Request("StopRecord") != null; }
        public static bool PauseRecord() { LastError = ""; return Request("PauseRecord") != null; }
        public static bool ResumeRecord() { LastError = ""; return Request("ResumeRecord") != null; }

        /// <summary>问 OBS 要录制保存目录（拿不到就返回空，调用方回退到配置里的路径）。</summary>
        public static string GetRecordDirectory()
        {
            var d = Request("GetRecordDirectory");
            if (d == null) return "";
            try
            {
                if (d.Value.TryGetProperty("recordDirectory", out var e)) return e.GetString() ?? "";
            }
            catch { }
            return "";
        }

        public static void Close()
        {
            try { _cts?.Cancel(); } catch { }
            try { _ws?.Abort(); } catch { }
            try { _ws?.Dispose(); } catch { }
            _ws = null;
            _identified = false;
        }
    }
}
