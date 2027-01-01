using System.Diagnostics;
using System.IO;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace AudioMon3tr
{
    public enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
    public enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    public class AudioEndpoint
    {
        public string Id = "";
        public string Name = "";
        public bool IsCapture;
        public override string ToString() { return Name; }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct PROPERTYKEY
    {
        public Guid fmtid;
        public int pid;
        public PROPERTYKEY(Guid g, int p) { fmtid = g; pid = p; }
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(2)] public ushort r1;
        [FieldOffset(4)] public ushort r2;
        [FieldOffset(6)] public ushort r3;
        [FieldOffset(8)] public IntPtr p;
        [FieldOffset(8)] public int i4;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int cProps);
        [PreserveSig] int GetAt(int iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams,
                     [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out int pdwState);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int pcDevices);
        [PreserveSig] int Item(int nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject { }

    /// <summary>
    /// IPolicyConfig —— 微软未公开但广泛使用的接口，用来设置系统默认播放/录音设备。
    /// 旧脚本 (AutoHotkey) 用的就是它，索引必须严格对应（IUnknown 之后第 11 个方法）。
    /// </summary>
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr pMixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr pMode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    internal class CPolicyConfigClient { }

    /// <summary>
    /// IPolicyConfigVista —— 老一套（Vista 时代）的默认设备切换接口。
    /// 和上面 IPolicyConfig 相比少了一个 ResetDeviceFormat，所以方法序号整体前移一位；
    /// 两套接口由不同的 COM 类实现，某些系统状态下 A 接口返回成功却不生效、B 接口才认。
    /// </summary>
    [ComImport, Guid("568b9108-44bf-40b4-9006-86afe5b5a620"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfigVista
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out IntPtr ppFormat);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr pMixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr pMode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
    }

    [ComImport, Guid("294935CE-F637-4E7C-A41B-AB255460B862")]
    internal class CPolicyConfigVistaClient { }

    public static class AudioEndpoints
    {
        private const int DEVICE_STATE_ACTIVE = 0x1;
        private const int STGM_READ = 0;
        private static readonly Guid PKEY_Device_FriendlyName_Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
        private const int PKEY_Device_FriendlyName_Pid = 14;

        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT pvar);
        [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr pvReserved, int dwCoInit);
        [DllImport("ole32.dll")] private static extern void CoUninitialize();

        /// <summary>在非 UI 线程里用 COM 前调用一次（成对使用 CoUninitialize）。</summary>
        public static void CoInit()
        {
            try { CoInitializeEx(IntPtr.Zero, 2 /*APARTMENTTHREADED*/); } catch { }
        }

        /// <summary>
        /// 线程池里用的一次性初始化（MTA）。为什么要它：后台线程没 CoInitialize 时，
        /// `new MMDeviceEnumeratorComObject()` 直接返回 CO_E_NOTINITIALIZED，
        /// 枚举结果是空列表 —— 表现就是"设备明明在，却判断成不在"（2026-11-04 23:39 踩到）。
        /// </summary>
        public static void CoInitMta()
        {
            try { CoInitializeEx(IntPtr.Zero, 0 /*MULTITHREADED*/); } catch { }
        }

        /// <summary>
        /// 创建设备枚举器而不碰我们自己的 ComImport 类。
        /// 坑：`new MMDeviceEnumeratorComObject() as IMMDeviceEnumerator` 会间歇性失败——
        /// NAudio 2.3.0 里也声明了同 CLSID 的 ComImport 类，一个进程内同一 CLSID 只缓存一份 RCW，
        /// 先创建的一方决定 RCW 的 .NET 类型，后创建的一方拿到的是"类型对不上"的 RCW → InvalidCastException。
        /// 实测表现：进程刚启动读默认设备正常，跑一段时间（NAudio 用过音频设备后）开始读不到默认设备，
        /// 于是输出锁失效、切设备全退化到子进程（每次卡 350–500 ms）。
        /// 用 CLSID 激活 + 直接 QI 我们的 IMMDeviceEnumerator 接口，绕开 RCW 类型。
        /// </summary>
        internal static IMMDeviceEnumerator CreateDeviceEnumerator()
        {
            try
            {
                Type t = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
                object obj = Activator.CreateInstance(t);
                var en = obj as IMMDeviceEnumerator;
                if (en == null && LastError.Length == 0) LastError = "IMMDeviceEnumerator 接口查询失败";
                return en;
            }
            catch (Exception ex)
            {
                LastError = "创建 IMMDeviceEnumerator 失败: " + ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }

        /// <summary>最近一次枚举/切换的错误说明（诊断用）。</summary>
        public static string LastError = "";

        /// <summary>
        /// 本进程音频代理"过期"后的冷却时间。过期时 SetDefaultEndpoint 会返回成功却完全不生效，
        /// 这时只有干净的子进程能切（实测 100% 生效）。命中冷却期就直接走子进程，
        /// 不再在本进程空转 8 次 —— 那是切一次要两三秒的元凶。
        /// </summary>
        private static DateTime _useExternalUntil = DateTime.MinValue;

        // 2026-12-13 性能：每 2 秒的守护/输出锁 tick 里 List() 要枚举 5 个端点 + 逐个读友好名（约 20–30ms），
        // 一拍读两次就是 60ms+，全部压在 UI 线程 → 就是"每 15 秒卡 200ms"的主因。加 1.5 秒租约缓存。
        private static List<AudioEndpoint> _renderCache, _captureCache;
        private static long _renderCacheAt = long.MinValue, _captureCacheAt = long.MinValue;
        private const long ListCacheMs = 1500;

        /// <summary>设备增删/切换后强制下次 List() 重新枚举。</summary>
        public static void InvalidateListCache()
        {
            System.Threading.Interlocked.Exchange(ref _renderCacheAt, long.MinValue);
            System.Threading.Interlocked.Exchange(ref _captureCacheAt, long.MinValue);
        }

        public static List<AudioEndpoint> List(EDataFlow flow)
        {
            bool render = flow != EDataFlow.eCapture;
            var cached = render ? _renderCache : _captureCache;
            long at = render
                ? System.Threading.Interlocked.Read(ref _renderCacheAt)
                : System.Threading.Interlocked.Read(ref _captureCacheAt);
            if (cached != null && at != long.MinValue && Environment.TickCount64 - at < ListCacheMs)
                return new List<AudioEndpoint>(cached);

            LastError = "";
            var list = new List<AudioEndpoint>();
            IMMDeviceCollection coll = null;
            IMMDeviceEnumerator enumerator = null;
            int idFail = 0; string idHr = "";
            try
            {
                enumerator = CreateDeviceEnumerator();
                if (enumerator == null)
                {
                    LastError = "无法取得 IMMDeviceEnumerator（COM 创建失败）";
                    return list;
                }
                int hr = enumerator.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out coll);
                if (hr != 0 || coll == null)
                {
                    LastError = "EnumAudioEndpoints 失败 hr=0x" + hr.ToString("X8");
                    return list;
                }
                int count;
                hr = coll.GetCount(out count);
                if (hr != 0)
                {
                    LastError = "GetCount 失败 hr=0x" + hr.ToString("X8");
                    return list;
                }
                var key = new PROPERTYKEY(PKEY_Device_FriendlyName_Fmtid, PKEY_Device_FriendlyName_Pid);
                for (int i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    IPropertyStore store = null;
                    try
                    {
                        if (coll.Item(i, out dev) != 0 || dev == null) continue;
                        string id;
                        int hrId = dev.GetId(out id);
                        if (hrId != 0 || string.IsNullOrEmpty(id))
                        {
                            idFail++;
                            if (idHr == "")
                            {
                                int st = -1;
                                try { dev.GetState(out st); } catch { }
                                idHr = "GetId=0x" + hrId.ToString("X8") + " state=" + st;
                            }
                        }
                        string name = "";
                        int hrOpen = dev.OpenPropertyStore(STGM_READ, out store);
                        if (hrOpen != 0 || store == null)
                        {
                            LastError = "OpenPropertyStore hr=0x" + hrOpen.ToString("X8");
                        }
                        else
                        {
                            PROPVARIANT pv;
                            int hrGet = store.GetValue(ref key, out pv);
                            if (hrGet != 0)
                            {
                                LastError = "GetValue hr=0x" + hrGet.ToString("X8");
                            }
                            else
                            {
                                if (pv.vt == 31 /*VT_LPWSTR*/ && pv.p != IntPtr.Zero)
                                    name = Marshal.PtrToStringUni(pv.p);
                                else
                                    LastError = "友好名 vt=" + pv.vt + "（不是字符串）";
                                PropVariantClear(ref pv);
                            }
                        }
                        if (!string.IsNullOrEmpty(name))
                            list.Add(new AudioEndpoint { Id = id, Name = name, IsCapture = flow == EDataFlow.eCapture });
                    }
                    catch (Exception ex)
                    {
                        LastError = "读取设备属性失败: " + ex.GetType().Name + " " + ex.Message;
                    }
                    finally
                    {
                        if (store != null) Marshal.ReleaseComObject(store);
                        if (dev != null) Marshal.ReleaseComObject(dev);
                    }
                }
                if (list.Count == 0 && count > 0 && LastError == "")
                    LastError = "枚举到 " + count + " 个端点，但都没取到友好名";
                else if (list.Count > 0 && list.Count < count && LastError == "")
                    LastError = "有 " + (count - list.Count) + " 个端点没取到友好名";
                LastListIdDiag = idFail == 0 ? "" : ("id失败 " + idFail + "/" + count + " " + idHr);
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                if (coll != null) Marshal.ReleaseComObject(coll);
                // 枚举器也必须释放：这个类每 2 秒的游戏 tick 都会被调用，
                // 不释放就是几万次 COM 引用泄漏，跑一整天后枚举会开始返回空列表
                // （现象：ID 读得到、设备名全空、"麦克风设置失败"误报）。
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            if (list.Count > 0)
            {
                if (render) { _renderCache = new List<AudioEndpoint>(list); System.Threading.Interlocked.Exchange(ref _renderCacheAt, Environment.TickCount64); }
                else { _captureCache = new List<AudioEndpoint>(list); System.Threading.Interlocked.Exchange(ref _captureCacheAt, Environment.TickCount64); }
            }
            return list;
        }

        public static List<AudioEndpoint> Outputs() { return List(EDataFlow.eRender); }
        public static List<AudioEndpoint> Inputs() { return List(EDataFlow.eCapture); }

        private static string FriendlyName(IMMDevice dev)
        {
            IPropertyStore store = null;
            try
            {
                if (dev.OpenPropertyStore(STGM_READ, out store) != 0 || store == null) return "";
                var key = new PROPERTYKEY(PKEY_Device_FriendlyName_Fmtid, PKEY_Device_FriendlyName_Pid);
                PROPVARIANT pv;
                if (store.GetValue(ref key, out pv) != 0) return "";
                string name = "";
                if (pv.vt == 31 && pv.p != IntPtr.Zero) name = Marshal.PtrToStringUni(pv.p);
                PropVariantClear(ref pv);
                return name ?? "";
            }
            catch { return ""; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }

        /// <summary>当前系统默认设备（控制台角色）的名字。</summary>
        public static string GetDefaultName(EDataFlow flow, ERole role = ERole.eConsole)
        {
            long t0 = Environment.TickCount64;
            string id = GetDefaultId(flow, role);
            string name = string.IsNullOrEmpty(id) ? "" : NameOf(flow, id);
            LastReadMs = Environment.TickCount64 - t0;
            return name;
        }

        /// <summary>最近一次读默认设备的耗时（毫秒）。UI 线程卡顿排查用。</summary>
        public static long LastReadMs = -1;

        /// <summary>
        /// 带重试的默认设备名读取。本进程偶尔会连续失败（音频代理忙碌、设备正在重建），
        /// 立刻再读一次基本就好；两次都空才返回空，调用方据此判断"本进程读不到"。
        /// LastError 保留最后一次失败的原因（写日志用）。
        /// </summary>
        public static string GetDefaultNameRetry(EDataFlow flow, ERole role = ERole.eConsole, int attempts = 2)
        {
            long t0 = Environment.TickCount64;
            for (int i = 0; i < attempts; i++)
            {
                string n = GetDefaultName(flow, role);
                if (!string.IsNullOrEmpty(n)) { LastReadMs = Environment.TickCount64 - t0; return n; }
            }
            LastReadMs = Environment.TickCount64 - t0;
            return "";
        }

        /// <summary>
        /// 详细诊断一次"读默认设备"，把每一步的 HRESULT 和耗时都写进返回串。
        /// 只在已经判定读不到的时候调用（本身不便宜），用来钉死到底哪一步坏了。
        /// </summary>
        public static string DiagDefaultName(EDataFlow flow, ERole role = ERole.eConsole)
        {
            var sb = new StringBuilder();
            long t0 = Environment.TickCount64;
            IMMDeviceEnumerator enumerator = null;
            IMMDevice dev = null;
            try
            {
                enumerator = CreateDeviceEnumerator();
                sb.Append("enumerator=" + (enumerator == null ? "null" : "ok"));
                if (enumerator == null) return sb.ToString();
                int hr = enumerator.GetDefaultAudioEndpoint(flow, role, out dev);
                sb.Append(", GetDefaultAudioEndpoint=0x" + hr.ToString("X8") + " dev=" + (dev == null ? "null" : "ok"));
                if (hr == 0 && dev != null)
                {
                    string id = null;
                    int hrId = dev.GetId(out id);
                    sb.Append(", GetId=0x" + hrId.ToString("X8") + " id=" + (string.IsNullOrEmpty(id) ? "空" : id));
                    if (hrId == 0 && !string.IsNullOrEmpty(id))
                    {
                        string rn = "";
                        try { rn = NameFromRegistry(flow, id) ?? ""; } catch (Exception ex) { sb.Append(", 注册表异常 " + ex.GetType().Name); }
                        sb.Append(", 注册表名=" + (rn == "" ? "空" : rn));
                        string nm = NameOf(flow, id) ?? "";
                        sb.Append(", NameOf=" + (nm == "" ? "空" : nm) + ", 匹配诊断{" + (LastNameDiag ?? "") + "}");
                        long tl = Environment.TickCount64;
                        int cnt = -1;
                        try { var l = List(flow); cnt = l.Count; } catch (Exception ex) { sb.Append(", List异常 " + ex.GetType().Name + ":" + ex.Message); }
                        sb.Append(", List=" + cnt + "个/" + (Environment.TickCount64 - tl) + "ms");
                        sb.Append(", ListId=" + (string.IsNullOrEmpty(LastListIdDiag) ? "全部ok" : LastListIdDiag));
                        if (cnt == 0) sb.Append(", ListLastError=" + (LastError ?? "空"));
                    }
                }
                else sb.Append(", LastError=" + (LastError ?? "空"));
            }
            catch (Exception ex) { sb.Append(", 异常 " + ex.GetType().Name + ": " + ex.Message); }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            sb.Append(", 总耗时=" + (Environment.TickCount64 - t0) + "ms");
            return sb.ToString();
        }

        // ---------------- 读不到时的兜底（全部不阻塞调用线程） ----------------
        // 2026-11-24 查明：守护/输出锁以前在 UI 线程上直接 spawn 自己（--default-name）并 WaitForExit，
        // 每 60 秒把消息循环钉住 235ms —— 这就是"鼠标每隔一分钟一顿"的来源。
        // 现在改成"发起请求 → 稍后取结果"，UI 线程永不等待。

        /// <summary>后台线程（MTA）最近一次读到的默认设备名。null=还没读过。</summary>
        public static volatile string BackgroundDefaultName = null;
        private static long _bgNameAt = long.MinValue;      // Environment.TickCount64
        private static long _bgKickAt = long.MinValue;
        private static int _bgBusy;
        private static long _bgLogAt = long.MinValue;       // 日志限频：读空时别每 2 秒刷一行

        /// <summary>后台读取结果的年龄（毫秒）；从没读过返回 int.MaxValue。</summary>
        public static int BackgroundDefaultNameAgeMs
        {
            get
            {
                long at = System.Threading.Interlocked.Read(ref _bgNameAt);
                if (at == long.MinValue) return int.MaxValue;
                long age = Environment.TickCount64 - at;
                return age < 0 ? 0 : (int)Math.Min(age, int.MaxValue);
            }
        }

        /// <summary>
        /// 让后台线程读一次默认设备名，立刻返回，绝不阻塞调用线程。
        /// 后台线程必须先 CoInitMta()，否则 COM 未初始化、枚举直接返回空
        /// （这就是以前"把读也放后台"反而更糟的原因）。
        /// </summary>
        public static void RequestBackgroundDefaultName(EDataFlow flow)
        {
            long now = Environment.TickCount64;
            long last = System.Threading.Interlocked.Read(ref _bgKickAt);
            if (last != long.MinValue && now - last < 800) return;          // 限频：800ms 内不重复排队
            if (System.Threading.Interlocked.CompareExchange(ref _bgKickAt, now, last) != last) return;
            if (System.Threading.Interlocked.CompareExchange(ref _bgBusy, 1, 0) != 0) return;
            try
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        CoInitMta();
                        string n = GetDefaultName(flow);
                        BackgroundDefaultName = n ?? "";
                        System.Threading.Interlocked.Exchange(ref _bgNameAt, Environment.TickCount64);
                        if (!string.IsNullOrEmpty(n))
                            Log.Write("默认设备读取: 本进程 UI 线程读空 → 后台线程读到「" + n + "」");
                        else
                        {
                            // 读空是常态（本进程 COM 失效期间每 2 秒都会来一次），日志限频 60 秒
                            long now2 = Environment.TickCount64;
                            long lastLog = System.Threading.Interlocked.Read(ref _bgLogAt);
                            if (lastLog == long.MinValue || now2 - lastLog >= 60000)
                            {
                                System.Threading.Interlocked.Exchange(ref _bgLogAt, now2);
                                Log.Write("默认设备读取: 后台线程也读不到（" + DiagDefaultName(flow) + "）");
                            }
                        }
                    }
                    catch (Exception ex) { Log.Write("默认设备读取: 后台线程异常 " + ex.Message); }
                    finally { System.Threading.Interlocked.Exchange(ref _bgBusy, 0); }
                });
            }
            catch { System.Threading.Interlocked.Exchange(ref _bgBusy, 0); }
        }

        // ---------------- 默认设备名后台轮询（2026-12-13）----------------
        // 为什么：本进程里一次"读默认设备"偶发要 200–300ms（OpenPropertyStore 被音频服务拖住），
        // 而输出锁每 2s 一拍、守护每 15s 一拍都在 UI 线程上读 —— 就是"每 15 秒卡 200ms"。
        // 改法：专用后台线程（MTA 已 CoInit）每 1.2s 读一次放进缓存，UI 线程只做字典读，0ms。
        private static System.Threading.Thread _pollThread;
        private static volatile bool _pollStop;

        /// <summary>启动默认设备名后台轮询线程（幂等）。</summary>
        public static void EnsureDefaultNamePoller()
        {
            if (_pollThread != null) return;
            lock (typeof(AudioEndpoints))
            {
                if (_pollThread != null) return;
                _pollThread = new System.Threading.Thread(() =>
                {
                    CoInitMta();
                    while (!_pollStop)
                    {
                        try
                        {
                            string n = GetDefaultName(EDataFlow.eRender);
                            BackgroundDefaultName = n ?? "";
                            System.Threading.Interlocked.Exchange(ref _bgNameAt, Environment.TickCount64);
                        }
                        catch { }
                        try { System.Threading.Thread.Sleep(1200); } catch { }
                    }
                });
                _pollThread.IsBackground = true;
                _pollThread.Name = "audio-default-name-poll";
                _pollThread.SetApartmentState(System.Threading.ApartmentState.MTA);
                _pollThread.Start();
                Log.Write("默认设备读取: 后台轮询线程已启动（1.2 秒一次，UI 线程只读缓存）");
            }
        }

        /// <summary>取最近的默认输出名（缓存）；缓存太旧会顺便踢一次后台读，返回 false。</summary>
        public static bool TryGetCachedRenderName(int maxAgeMs, out string name)
        {
            name = BackgroundDefaultName;
            int age = BackgroundDefaultNameAgeMs;
            if (age <= maxAgeMs && !string.IsNullOrEmpty(name)) return true;
            if (age > maxAgeMs) RequestBackgroundDefaultName(EDataFlow.eRender);
            return false;
        }

        /// <summary>子进程最近一次读到的"真实默认设备名"。null=还没读过。</summary>
        public static volatile string LastExternalDefaultName = null;
        private static long _extNameAt = long.MinValue;
        private static long _extKickAt = long.MinValue;
        private static int _extBusy;

        /// <summary>子进程读取结果的年龄（毫秒）；从没读过返回 int.MaxValue。</summary>
        public static int LastExternalDefaultNameAgeMs
        {
            get
            {
                long at = System.Threading.Interlocked.Read(ref _extNameAt);
                if (at == long.MinValue) return int.MaxValue;
                long age = Environment.TickCount64 - at;
                return age < 0 ? 0 : (int)Math.Min(age, int.MaxValue);
            }
        }

        /// <summary>
        /// 让子进程读一次"真实状态"，立刻返回。限频 3 分钟 —— 起一个进程很重，
        /// 但本进程 COM 彻底失效时只有它还能说真话。
        /// </summary>
        public static void RequestExternalDefaultName(EDataFlow flow, string reason)
        {
            long now = Environment.TickCount64;
            long last = System.Threading.Interlocked.Read(ref _extKickAt);
            if (last != long.MinValue && now - last < 2000) return;         // 限频：2 秒（核实要快，起进程本身就几十毫秒）
            if (System.Threading.Interlocked.CompareExchange(ref _extKickAt, now, last) != last) return;
            if (System.Threading.Interlocked.CompareExchange(ref _extBusy, 1, 0) != 0) return;
            try
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        string n = GetDefaultNameExternal(flow);
                        if (n == null) { Log.Write("子进程读默认设备: 失败（" + (reason ?? "") + "）"); return; }
                        LastExternalDefaultName = n;
                        System.Threading.Interlocked.Exchange(ref _extNameAt, Environment.TickCount64);
                        Log.Write("子进程读默认设备: " + (string.IsNullOrEmpty(n) ? "(空)" : "「" + n + "」") +
                                  " ← " + (reason ?? ""));
                    }
                    catch (Exception ex) { Log.Write("子进程读默认设备异常: " + ex.Message); }
                    finally { System.Threading.Interlocked.Exchange(ref _extBusy, 0); }
                });
            }
            catch { System.Threading.Interlocked.Exchange(ref _extBusy, 0); }
        }

        /// <summary>系统主音量 0~100（失败返回 -1）。</summary>
        public static int GetMasterVolume()
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    var v = AcquireEndpointVolume();
                    if (v == null) return -1;
                    float f;
                    if (v.GetMasterVolumeLevelScalar(out f) == 0) return (int)Math.Round(f * 100f);
                }
                catch (Exception ex) { LastError = ex.Message; }
                ResetEndpointVolume();          // 缓存失效（比如默认设备变了）就重开一次
            }
            return -1;
        }

        public static bool SetMasterVolume(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    var v = AcquireEndpointVolume();
                    if (v == null) return false;
                    Guid ctx = Guid.Empty;
                    if (v.SetMasterVolumeLevelScalar(percent / 100f, ctx) != 0) { ResetEndpointVolume(); continue; }
                    bool mute;
                    if (v.GetMute(out mute) == 0 && mute) v.SetMute(false, ctx);
                    return true;
                }
                catch (Exception ex) { LastError = ex.Message; }
                ResetEndpointVolume();
            }
            return false;
        }

        public static bool IsMasterMuted()
        {
            try
            {
                var v = AcquireEndpointVolume();
                if (v == null) return false;
                bool m;
                return v.GetMute(out m) == 0 && m;
            }
            catch { return false; }
        }

        private static IAudioEndpointVolume _epVolume;
        private static string _epVolumeDeviceId = "";
        private static DateTime _epVolumeStamp = DateTime.MinValue;
        private static readonly object _epLock = new object();

        /// <summary>
        /// 缓存的音量接口（每次滚轮都重开 COM 会明显卡顿，所以常驻）。
        /// 注意：缓存的接口是绑在"当前默认设备"上的——默认设备一变（比如 FxSound 抢过去、
        /// 或者切了输出），还拿旧接口就会**控制到另一台设备**、读到别的设备的音量（常见现象：
        /// 调好音量几秒后自己变回 100%）。所以每 2 秒核对一次设备 ID，变了就重开。
        /// </summary>
        internal static IAudioEndpointVolume AcquireEndpointVolume()
        {
            lock (_epLock)
            {
                bool needCheck = _epVolume == null ||
                                 (DateTime.Now - _epVolumeStamp).TotalMilliseconds > 2000;
                if (needCheck)
                {
                    string curId = GetDefaultId(EDataFlow.eRender, ERole.eMultimedia);
                    if (_epVolume == null ||
                        (!string.IsNullOrEmpty(curId) && !string.Equals(curId, _epVolumeDeviceId, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (_epVolume != null) { try { Marshal.ReleaseComObject(_epVolume); } catch { } }
                        _epVolume = OpenEndpointVolume();
                        _epVolumeDeviceId = curId ?? "";
                    }
                    _epVolumeStamp = DateTime.Now;
                }
                return _epVolume;
            }
        }

        internal static void ResetEndpointVolume()
        {
            lock (_epLock)
            {
                if (_epVolume != null)
                {
                    try { Marshal.ReleaseComObject(_epVolume); } catch { }
                    _epVolume = null;
                }
                _epVolumeDeviceId = "";
            }
        }

        internal static IAudioEndpointVolume OpenEndpointVolume()
        {
            LastError = "";
            IMMDevice dev = null;
            IMMDeviceEnumerator enumerator = null;
            try
            {
                enumerator = CreateDeviceEnumerator();
                if (enumerator == null) { LastError = "无法创建 IMMDeviceEnumerator"; return null; }
                int hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out dev);
                if (hr != 0 || dev == null) { LastError = "取默认输出设备失败 hr=0x" + hr.ToString("X8"); return null; }
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                hr = dev.Activate(ref iid, 1, IntPtr.Zero, out o);
                if (hr != 0 || o == null) { LastError = "激活音量接口失败 hr=0x" + hr.ToString("X8"); return null; }
                return o as IAudioEndpointVolume;
            }
            catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; return null; }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        /// <summary>当前系统默认设备的端点 ID。</summary>
        public static string GetDefaultId(EDataFlow flow, ERole role = ERole.eConsole)
        {
            LastError = "";
            IMMDevice dev = null;
            IMMDeviceEnumerator enumerator = null;
            try
            {
                enumerator = CreateDeviceEnumerator();
                if (enumerator == null) { LastError = "无法取得 IMMDeviceEnumerator"; return ""; }
                int hr = enumerator.GetDefaultAudioEndpoint(flow, role, out dev);
                if (hr != 0 || dev == null)
                {
                    LastError = "GetDefaultAudioEndpoint hr=0x" + hr.ToString("X8");
                    return "";
                }
                string id;
                if (dev.GetId(out id) != 0) return "";
                return id ?? "";
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                return "";
            }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        /// <summary>最近一次 NameOf 失败时的匹配诊断（List 里的 id=name 样本）。</summary>
        public static volatile string LastNameDiag = "";
        /// <summary>最近一次 List 里 GetId 失败的诊断（0 个失败时为空）。</summary>
        public static volatile string LastListIdDiag = "";

        private static string NameOf(EDataFlow flow, string id)
        {
            // 2026-11-24 查明：注册表里的 {a45c254e...},2 是"设备描述"（如"耳机"），
            // 不是端点友好名（"耳机 (Realtek(R) Audio)"），拿它当名字会让所有按名字
            // 比对的逻辑（输出锁/链路校验）全部错位 —— 所以必须先用 COM 枚举取真名，
            // 注册表只作最后兜底，且只接受带 " (…)" 的完整名。
            try
            {
                var list = List(flow);
                var sb = new StringBuilder();
                sb.Append("list=" + list.Count);
                for (int i = 0; i < list.Count && i < 6; i++)
                {
                    string lid = list[i].Id ?? "null";
                    if (lid.Length > 46) lid = "…" + lid.Substring(lid.Length - 46);
                    sb.Append(" | " + lid + "=" + list[i].Name);
                }
                sb.Append(" | 查=" + id);
                LastNameDiag = sb.ToString();
                foreach (var e in list)
                    if (string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) { LastNameDiag = "list命中"; return e.Name; }
            }
            catch (Exception ex) { LastNameDiag = "list异常 " + ex.GetType().Name + ":" + ex.Message; }

            // 最后兜底：注册表（只在 COM 枚举彻底拿不到时用）
            try
            {
                string rn = NameFromRegistry(flow, id);
                if (!string.IsNullOrEmpty(rn))
                {
                    LastNameDiag = (LastNameDiag ?? "") + " | 注册表兜底=" + rn;
                    return rn;
                }
            }
            catch { }
            return "";
        }

        /// <summary>从注册表读端点友好名（COM 失效时的兜底）。</summary>
        public static string NameFromRegistry(EDataFlow flow, string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            try
            {
                // 端点 ID 形如 "{0.0.0.00000000}.{3c9ceeb6-...}"，
                // 而注册表子键名只取末尾那段 "{3c9ceeb6-...}"。
                // 2026-11-24 修：以前用 id.Trim('{','}') 拼路径，对这种带前缀的 ID 会拼出
                // "0.0.0.00000000}.{3c9..." 这种不存在的键，注册表兜底一直静默失效。
                int b = id.LastIndexOf('{');
                string keyName = b >= 0 ? id.Substring(b) : "{" + id.Trim('{', '}') + "}";
                string flowName = flow == EDataFlow.eCapture ? "Capture" : "Render";
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + flowName + @"\" + keyName + @"\Properties"))
                {
                    if (k == null) return "";
                    // PKEY_Device_FriendlyName（端点友好名，"耳机 (Realtek(R) Audio)" 这种）
                    object v14 = k.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},14");
                    if (v14 is string s14 && s14.Length > 0) return s14;
                    // PKEY_Device_DeviceDesc（"耳机"）——只有当它本身就是带括号的完整名时才用，
                    // 否则会把"耳机"当成"耳机 (Realtek(R) Audio)"的名字，导致按名字比对全部错位。
                    object v2 = k.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2");
                    if (v2 is string s2 && s2.IndexOf(" (", StringComparison.Ordinal) > 0) return s2;
                    return "";
                }
            }
            catch { return ""; }
        }

        /// <summary>
        /// 唤醒一个端点：USB 音频设备空闲后会进入选择性挂起，
        /// 此时 IPolicyConfig 可能返回成功却不生效。这里 Activate 一次把它叫醒。
        /// </summary>
        public static void WakeEndpoint(string deviceId)
        {
            IMMDeviceEnumerator en = null;
            try
            {
                if (string.IsNullOrEmpty(deviceId)) return;
                en = CreateDeviceEnumerator();
                if (en == null) return;
                IMMDevice dev;
                int hr = en.GetDevice(deviceId, out dev);
                if (hr != 0 || dev == null) return;
                // 取一次音量接口，这会触发端点激活（对睡眠中的 USB 声卡有效）
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                dev.Activate(ref iid, 1, IntPtr.Zero, out o);
                if (o != null) Marshal.ReleaseComObject(o);
                Marshal.ReleaseComObject(dev);
            }
            catch { }
            finally { if (en != null) Marshal.ReleaseComObject(en); }
        }

        /// <summary>
        /// 兜底：把切换交给一个全新进程去做。
        /// 原因：长期运行的进程里，COM 音频代理可能过期——
        /// 表现为 SetDefaultEndpoint 返回成功却完全不生效（日志里会看到「此刻: &lt;名字读不到&gt;」）。
        /// 而新进程一切正常，所以这里直接 spawn 自己（--set-default / --set-mic）。
        /// </summary>
        /// <summary>最近一次子进程切换后它读到的"实际默认设备名"（给日志和弹窗用真话）。</summary>
        public static string LastExternalActual = "";

        private static bool TryExternalSwitch(EDataFlow flow, string deviceName)
        {
            try
            {
                string exe = "";
                try { exe = Process.GetCurrentProcess().MainModule.FileName; } catch { }
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;

                // 必须给设备名加引号！ProcessStartInfo 会按空格切分参数：
                // 不加引号时 "--set-default=扬声器 (花再 Halo PixelBar)" 被切成
                // "--set-default=扬声器" + "(花再" + "Halo" + "PixelBar)"，
                // 子进程就拿"扬声器"去模糊匹配 → 命中第一个含"扬声器"的端点（Realtek / XIBERIA 等），
                // 切到别的设备还报"成功"。这就是"切花再永远失败"的真正原因（2026-11-04 23:38 定位）。
                string arg = (flow == EDataFlow.eCapture ? "--set-mic=" : "--set-default=") +
                             "\"" + deviceName + "\"";
                var psi = new ProcessStartInfo(exe, arg)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var pr = Process.Start(psi))
                {
                    if (pr == null) return false;
                    string stdout = "";
                    try { stdout = pr.StandardOutput.ReadToEnd(); } catch { }
                    if (!pr.WaitForExit(9000)) { try { pr.Kill(); } catch { } return false; }

                    // 关键：以子进程自己的判定为准。
                    // 本进程的音频枚举可能已经坏了（读出来是空/名字读不到），用它核对会误判失败。
                    bool ok = pr.ExitCode == 0;
                    string tail = "", actual = "";
                    try
                    {
                        foreach (string raw in stdout.Split('\n'))
                        {
                            string ln = raw.Trim();
                            if (ln.Contains("结果:")) tail = ln;
                            // 子进程会打印「切换后: <设备名>」，拿它当"真话"回填给上层日志/弹窗
                            if (ln.StartsWith("切换后:")) actual = ln.Substring("切换后:".Length).Trim();
                        }
                    }
                    catch { }
                    LastExternalActual = actual;
                    // 真话优先：子进程可能"报成功"但读回来是别的设备（实测被 XIBERIA Audio Center 抢回去）
                    string mismatch = "";
                    if (ok && !string.IsNullOrEmpty(actual) &&
                        !string.Equals(actual, deviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        ok = false;
                        mismatch = "（子进程报成功，但读回来是「" + actual + "」）";
                        LastError = "切换被抢回：" + actual;
                    }
                    Log.Write("子进程切换 " + (ok ? "成功" : "失败") + ": " + deviceName +
                              "（退出码 " + pr.ExitCode +
                              (string.IsNullOrEmpty(actual) ? "" : "，切换后=" + actual) +
                              (string.IsNullOrEmpty(tail) ? "" : "，" + tail) + "）" + mismatch);
                    return ok;
                }
            }
            catch (Exception ex)
            {
                LastError = "子进程切换异常: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 用子进程读"真实的"默认设备名。
        /// 本进程的音频枚举在长期运行后会失效（返回空/名字读不到），
        /// 所以守护/校验这类关键判断必须走这里。
        /// </summary>
        public static string GetDefaultNameExternal(EDataFlow flow)
        {
            try
            {
                string exe = "";
                try { exe = Process.GetCurrentProcess().MainModule.FileName; } catch { }
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return null;
                var psi = new ProcessStartInfo(exe, "--default-name=" + (flow == EDataFlow.eCapture ? "capture" : "render"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var pr = Process.Start(psi))
                {
                    if (pr == null) return null;
                    string outp = "";
                    try { outp = pr.StandardOutput.ReadToEnd(); } catch { }
                    pr.WaitForExit(5000);
                    foreach (string raw in (outp ?? "").Split('\n'))
                    {
                        string ln = raw.Trim();
                        if (ln.Length == 0) continue;
                        if (ln.StartsWith("AudioMon3tr 诊断输出")) continue;
                        if (ln.StartsWith("(")) continue;
                        if (ln.Contains("本输出同时保存")) continue;
                        return ln;
                    }
                    return "";
                }
            }
            catch { return null; }
        }

        /// <summary>单独把某个角色设到指定端点（有些机器上"通信"角色会被系统单独锁住）。</summary>
        private static bool SetRoleIndividually(string deviceId, ERole role)
        {
            try
            {
                var pc = new CPolicyConfigClient() as IPolicyConfig;
                if (pc == null) return false;
                int hr = pc.SetDefaultEndpoint(deviceId, role);
                Marshal.ReleaseComObject(pc);
                return hr >= 0;
            }
            catch { return false; }
        }

        /// <summary>诊断用：清掉可能过期的内部状态。</summary>
        public static void ResetForDiagnostics()
        {
            ResetEndpointVolume();
            LastError = "";
        }

        /// <summary>把某个端点设为系统默认设备；allRoles=true 时同时设置 控制台/多媒体/通信。</summary>
        public static bool SetDefault(string deviceId, bool allRoles)
        {
            LastError = "";
            if (string.IsNullOrEmpty(deviceId)) { LastError = "设备 ID 为空"; return false; }
            try
            {
                var pc = new CPolicyConfigClient() as IPolicyConfig;
                if (pc == null) { LastError = "无法创建 IPolicyConfig"; return false; }
                bool ok = true;
                int roles = allRoles ? 3 : 1;
                for (int r = 0; r < roles; r++)
                {
                    int hr = pc.SetDefaultEndpoint(deviceId, (ERole)r);
                    if (hr < 0)
                    {
                        ok = false;
                        LastError = "SetDefaultEndpoint(role=" + r + ") hr=0x" + hr.ToString("X8");
                    }
                }
                Marshal.ReleaseComObject(pc);

                ResetEndpointVolume();      // 默认设备可能变了，音量缓存作废
                return ok;
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }


        /// <summary>
        /// 用 Vista 那套接口再设一次。
        /// 为什么需要：实测（2026-10-26）系统默认卡在「FxSound Audio Enhancer」上时，
        /// IPolicyConfig 的 SetDefaultEndpoint 对「控制台/多媒体」返回成功却完全不生效
        /// （通信角色却能切），两套接口由不同 COM 类实现，这里作为备用路径。
        /// </summary>
        public static bool SetDefaultVista(string deviceId, bool allRoles)
        {
            if (string.IsNullOrEmpty(deviceId)) return false;
            try
            {
                var pc = new CPolicyConfigVistaClient() as IPolicyConfigVista;
                if (pc == null) { LastError = "无法创建 IPolicyConfigVista"; return false; }
                bool ok = true;
                for (int r = 0; r < (allRoles ? 3 : 1); r++)
                    if (pc.SetDefaultEndpoint(deviceId, (ERole)r) < 0) ok = false;
                Marshal.ReleaseComObject(pc);
                return ok;
            }
            catch (Exception ex) { LastError = "Vista: " + ex.GetType().Name + " " + ex.Message; return false; }
        }

        /// <summary>三个角色当前实际指向哪台设备（名字 + ID 后 10 位），失败时连同 hr 一起吐出来，诊断用。</summary>
        public static string DescribeDefaults(EDataFlow flow)
        {
            var sb = new StringBuilder();
            string[] label = { "控制台", "多媒体", "通信" };
            for (int r = 0; r < 3; r++)
            {
                string id = GetDefaultId(flow, (ERole)r);
                string err = LastError;
                if (r > 0) sb.Append("   ");
                sb.Append(label[r]).Append("=");
                if (string.IsNullOrEmpty(id))
                    sb.Append("<空").Append(string.IsNullOrEmpty(err) ? "" : " " + err).Append(">");
                else
                {
                    string nm = NameOf(flow, id);
                    string err2 = LastError;      // NameOf 内部枚举失败时的错误，别再把它吞掉
                    sb.Append(ShortId(id)).Append("/").Append(nm);
                    if (string.IsNullOrEmpty(nm))
                        sb.Append("<名字读不到").Append(string.IsNullOrEmpty(err2) ? "" : " " + err2).Append(">");
                }
            }
            return sb.ToString();
        }

        /// <summary>端点 ID 太长，日志里只留尾部（尾部的 GUID 就足够区分设备）。</summary>
        public static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            return id.Length <= 10 ? id : id.Substring(id.Length - 10);
        }

        /// <summary>
        /// 按设备名把默认设备切过去，带重试和读回确认。
        /// 为什么需要：游戏启动/关闭、FxSound 被结束的那几秒，Windows 音频栈正在重配置，
        /// 这时候枚举设备或设置默认设备会直接失败（读回来甚至是空的）。
        /// 原地重试几秒就能熬过这段窗口。
        /// </summary>
        public static bool SetDefaultByNameRetry(EDataFlow flow, string deviceName, bool allRoles,
                                                 int attempts = 2, int gapMs = 150)
        {
            if (string.IsNullOrEmpty(deviceName)) { LastError = "设备名为空"; return false; }
            // 刚在冷却期内已经确认"本进程切不动"了：直接交给子进程，别在本进程空转
            if (DateTime.UtcNow < _useExternalUntil && TryExternalSwitch(flow, deviceName)) return true;
            bool triedVista = false;
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    ResetEndpointVolume();          // 设备可能变了，音量缓存作废
                    // 同名"影子端点"很常见：全部试一遍，谁生效算谁
                    var candidates = new System.Collections.Generic.List<AudioEndpoint>();
                    foreach (var cand in List(flow))
                        if (string.Equals(cand.Name, deviceName, StringComparison.OrdinalIgnoreCase)) candidates.Add(cand);
                    if (candidates.Count == 0)
                    {
                        var loose = FindByName(flow, deviceName);
                        if (loose != null) candidates.Add(loose);
                    }
                    AudioEndpoint ep = candidates.Count > 0 ? candidates[0] : null;
                    bool switched = false;
                    foreach (var cand in candidates)
                    {
                        WakeEndpoint(cand.Id);
                        SetDefault(cand.Id, allRoles);
                        if (AllRolesMatch(flow, cand.Id, cand.Name, allRoles)) { ep = cand; switched = true; break; }
                    }
                    if (switched)
                    {
                        if (i > 0) Log.Write("切默认设备成功（重试 " + i + " 次，候选 " + candidates.Count + "）: " + ep.Name);
                        return true;
                    }
                    if (ep != null)
                    {
                        // 先叫醒端点（游戏/睡眠后常见"返回成功但不生效"）
                        if (i == 1 || i == 3) WakeEndpoint(ep.Id);

                        SetDefault(ep.Id, allRoles);
                        // 逐个角色核对：只要还有一个角色没到位就继续重试
                        // （FxSound 会抢"控制台/多媒体"，Windows 有时会挡住"通信"）
                        if (AllRolesMatch(flow, ep.Id, allRoles))
                        {
                            if (i > 0) Log.Write("切默认设备成功（重试 " + i + " 次）: " + ep.Name);
                            return true;
                        }
                        // 有的机器上"通信"角色会被系统单独锁住：逐角色补设一次
                        if (allRoles && ep != null)
                        {
                            for (int r = 1; r < 3; r++)
                            {
                                string idNow = GetDefaultId(flow, (ERole)r);
                                bool sameId = !string.IsNullOrEmpty(idNow) &&
                                              string.Equals(idNow, ep.Id, StringComparison.OrdinalIgnoreCase);
                                bool sameName = string.Equals(GetDefaultName(flow, (ERole)r), ep.Name, StringComparison.OrdinalIgnoreCase);
                                if (!sameId && !sameName)
                                {
                                    SetRoleIndividually(ep.Id, (ERole)r);
                                    System.Threading.Thread.Sleep(120);
                                    if (AllRolesMatch(flow, ep.Id, ep.Name, allRoles))
                                    {
                                        Log.Write("逐角色补设成功（角色 " + r + "）: " + ep.Name);
                                        return true;
                                    }
                                }
                            }
                        }

                        // IPolicyConfig 报成功却没生效 —— 换另一套接口再试（一次就够了，避免来回打架）
                        if (!triedVista)
                        {
                            triedVista = true;
                            Log.Write("IPolicyConfig 报成功但没生效，改用 IPolicyConfigVista 再试 [" + ep.Name + "]" +
                                      "（此刻: " + DescribeDefaults(flow) + "）");
                            SetDefaultVista(ep.Id, allRoles);
                            if (AllRolesMatch(flow, ep.Id, allRoles))
                            {
                                Log.Write("IPolicyConfigVista 生效了: " + ep.Name);
                                return true;
                            }
                        }
                    }
                    else
                    {
                        Log.Write("按名字找不到设备「" + deviceName + "」" +
                                  (string.IsNullOrEmpty(LastError) ? "" : "（" + LastError + "）") +
                                  "；当前实际: " + DescribeDefaults(flow));
                    }
                }
                catch (Exception ex) { LastError = ex.Message; }
                System.Threading.Thread.Sleep(gapMs);
            }
            // 走到这里说明本进程怎么都切不动了 —— 交给子进程，并记下"之后一段时间直接走子进程"
            if (TryExternalSwitch(flow, deviceName))
            {
                _useExternalUntil = DateTime.UtcNow.AddMinutes(15);
                return true;
            }

            Log.Write("切默认设备最终失败: 目标=" + deviceName +
                      "  LastError=" + (LastError ?? "") + "  实际: " + DescribeDefaults(flow));
            return false;
        }

        /// <summary>
        /// 按名字切默认设备（热键动作用的"快路"）：本进程试一次 → 不生效立刻交子进程。
        /// 冷启动第一次切最坏 ~1 秒，之后 15 分钟内直接走子进程（~0.4 秒），不再空转。
        /// </summary>
        public static bool SetByNameFast(EDataFlow flow, string deviceName, bool allRoles)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (string.IsNullOrEmpty(deviceName)) { LastError = "设备名为空"; return false; }

            bool externalFirst = DateTime.UtcNow < _useExternalUntil;
            if (externalFirst && TryExternalSwitch(flow, deviceName))
            {
                if (sw.ElapsedMilliseconds > 800)
                    Log.Write("切设备 " + sw.ElapsedMilliseconds + "ms（子进程）: " + deviceName);
                return true;
            }

            var ep = FindByName(flow, deviceName);
            if (ep != null)
            {
                WakeEndpoint(ep.Id);
                SetDefault(ep.Id, allRoles);
                if (AllRolesMatch(flow, ep.Id, ep.Name, allRoles))
                {
                    LastError = "";
                    if (sw.ElapsedMilliseconds > 800)
                        Log.Write("切设备 " + sw.ElapsedMilliseconds + "ms（本进程）: " + deviceName);
                    return true;
                }
                if (allRoles && SetDefaultVista(ep.Id, allRoles) &&
                    AllRolesMatch(flow, ep.Id, ep.Name, allRoles))
                {
                    LastError = "";
                    return true;
                }
            }

            // 本进程不行（长期运行后必然如此）→ 交子进程，并进入 15 分钟"直接走子进程"状态
            if (TryExternalSwitch(flow, deviceName))
            {
                _useExternalUntil = DateTime.UtcNow.AddMinutes(15);
                Log.Write("切设备 " + sw.ElapsedMilliseconds + "ms（本进程不生效，改用子进程）: " + deviceName +
                          "  LastError=" + (LastError ?? ""));
                return true;
            }
            return false;
        }

        /// <summary>
        /// 等「默认设备不再是某台（名字里包含这段字样）的设备」。
        /// 为什么要等：FxSound 关电源之后要过一两秒才真正让出默认设备，
        /// 这期间去抢默认设备一定会被它抢回去（表现为「切默认输出失败」）。
        /// 这里用纯 Core Audio 读取反复问（不 spawn 任何进程，不会有声音卡顿）。
        /// </summary>
        public static bool WaitDefaultNameLeaves(EDataFlow flow, string namePart, int timeoutMs)
        {
            int waited = 0;
            while (waited < timeoutMs)
            {
                string now = GetDefaultName(flow);
                if (!string.IsNullOrEmpty(now) &&
                    now.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) < 0)
                    return true;
                System.Threading.Thread.Sleep(150);
                waited += 150;
            }
            return false;
        }

        /// <summary>
        /// 开关某个输出端点的「系统音频增强」（= 设置里那个"音频增强"开关，底层是
        /// PKEY_AudioEndpoint_Disable_SysFx）。enabled=false 表示关闭增强。
        ///
        /// 为什么不用直接写注册表：HKLM\...\MMDevices\...\FxProperties 归 SYSTEM/TrustedInstaller
        /// 所有，连管理员权限都写不进去（实测 New-ItemProperty 静默失败）。
        /// 走 IPolicyConfig.SetPropertyValue(bFxStore=1) 是让音频服务替我们写，权限没问题。
        /// </summary>
        public static bool SetEndpointEffectsEnabled(string deviceId, bool enabled)
        {
            var key = new PROPERTYKEY(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 5);
            try
            {
                var pc = new CPolicyConfigClient() as IPolicyConfig;
                if (pc == null) { LastError = "无法创建 IPolicyConfig"; return false; }
                PROPVARIANT pv;
                pv.vt = 19;                     // VT_UI4
                pv.r1 = 0; pv.r2 = 0; pv.r3 = 0;
                pv.p = IntPtr.Zero;
                pv.i4 = enabled ? 0 : 1;        // 1 = 关闭系统增强
                int hr = pc.SetPropertyValue(deviceId, 1 /*FX store*/, ref key, ref pv);
                Marshal.ReleaseComObject(pc);
                if (hr < 0) { LastError = "SetPropertyValue hr=0x" + hr.ToString("X8"); return false; }
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>按端点 ID 打开音量接口（用于单个设备，而不是当前默认设备）。</summary>
        internal static IAudioEndpointVolume OpenEndpointVolumeById(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return null;
            IMMDevice dev = null;
            IMMDeviceEnumerator en = null;
            try
            {
                en = CreateDeviceEnumerator();
                if (en == null) return null;
                if (en.GetDevice(deviceId, out dev) != 0 || dev == null) return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                if (dev.Activate(ref iid, 1, IntPtr.Zero, out o) != 0 || o == null) return null;
                return o as IAudioEndpointVolume;
            }
            catch { return null; }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        /// <summary>读某台设备自己的音量与静音状态。返回 false 表示读不到。</summary>
        public static bool GetEndpointVolume(string deviceId, out int percent, out bool muted)
        {
            percent = -1; muted = false;
            var v = OpenEndpointVolumeById(deviceId);
            if (v == null) return false;
            try
            {
                float f; bool m;
                if (v.GetMasterVolumeLevelScalar(out f) != 0) return false;
                v.GetMute(out m);
                percent = (int)Math.Round(f * 100f);
                muted = m;
                return true;
            }
            catch { return false; }
            finally { Marshal.ReleaseComObject(v); }
        }

        /// <summary>设置某台设备自己的音量（0~100）。</summary>
        public static bool SetEndpointVolume(string deviceId, int percent)
        {
            var v = OpenEndpointVolumeById(deviceId);
            if (v == null) return false;
            try
            {
                if (percent < 0) percent = 0;
                if (percent > 100) percent = 100;
                return v.SetMasterVolumeLevelScalar(percent / 100f, Guid.Empty) == 0;
            }
            catch { return false; }
            finally { Marshal.ReleaseComObject(v); }
        }

        /// <summary>设置某台设备的静音状态。</summary>
        public static bool SetEndpointMuted(string deviceId, bool muted)
        {
            var v = OpenEndpointVolumeById(deviceId);
            if (v == null) return false;
            try { return v.SetMute(muted, Guid.Empty) == 0; }
            catch { return false; }
            finally { Marshal.ReleaseComObject(v); }
        }

        /// <summary>三个角色是不是都指向 deviceId。</summary>
        private static bool AllRolesMatch(EDataFlow flow, string deviceId, bool allRoles)
        {
            return AllRolesMatch(flow, deviceId, null, allRoles);
        }

        /// <summary>
        /// 校验三个角色是否都指向目标。
        /// 端点 ID 在"换 USB 口 / 设备重建"后会变，所以额外允许"名字一致"也算成功，
        /// 否则会出现「明明切过去了却一直报失败」。
        /// </summary>
        private static bool AllRolesMatch(EDataFlow flow, string deviceId, string deviceName, bool allRoles)
        {
            for (int r = 0; r < (allRoles ? 3 : 1); r++)
            {
                string idNow = GetDefaultId(flow, (ERole)r);
                if (!string.IsNullOrEmpty(idNow) && string.Equals(idNow, deviceId, StringComparison.OrdinalIgnoreCase))
                    continue;
                // ID 不一致时用"该角色的名字"兜底（不能只比控制台，
                // 否则通信角色还锁在旧设备上也会被判成功）
                if (!string.IsNullOrEmpty(deviceName))
                {
                    string nameNow = GetDefaultName(flow, (ERole)r);
                    if (string.Equals(nameNow, deviceName, StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                return false;
            }
            return true;
        }

        /// <summary>把三个角色统一到"控制台"当前那台设备（手动修复用）。</summary>
        /// <summary>
        /// 三个角色有没有跑偏（控制台/多媒体/通信 不是同一台设备）。
        /// Windows 有时会把"通信"单独指到别处（比如连过耳机之后），
        /// 表现就是设置页显示一台、实际出声另一台。
        /// </summary>
        public static bool RolesDrifted()
        {
            string c = GetDefaultId(EDataFlow.eRender, ERole.eConsole);
            if (string.IsNullOrEmpty(c)) return false;
            for (int r = 1; r < 3; r++)
            {
                string now = GetDefaultId(EDataFlow.eRender, (ERole)r);
                if (string.IsNullOrEmpty(now)) continue;
                if (!string.Equals(now, c, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>角色跑偏才统一（内部走同一套逐角色补设逻辑）。</summary>
        public static string UnifyRolesIfNeeded()
        {
            if (!RolesDrifted()) return null;
            string name = GetDefaultName(EDataFlow.eRender, ERole.eConsole);
            if (string.IsNullOrEmpty(name)) return "读不到控制台默认设备名";
            // 长期运行后本进程 COM 读数可能陈旧：内置模式下控制台名读到 FxSound 虚拟设备时
            // 绝不能把三个角色统一到它上面（2026-12-17 定位：启动时这一步反而把默认设成了 FxSound）。
            if (name.IndexOf("FxSound", StringComparison.OrdinalIgnoreCase) >= 0)
                return "控制台默认停在 FxSound 虚拟设备，跳过统一（等音频守护切回物理设备）";
            bool ok = SetDefaultByNameRetry(EDataFlow.eRender, name, true, 3, 250);
            return ok ? ("三个角色已统一到「" + name + "」") : ("统一失败: " + name);
        }

        public static string UnifyRoles()
        {
            string id = GetDefaultId(EDataFlow.eRender, ERole.eConsole);
            if (string.IsNullOrEmpty(id)) return "读不到当前默认输出";
            bool ok = SetDefault(id, true);
            string name = NameOf(EDataFlow.eRender, id);
            return ok ? ("三个角色已统一到「" + name + "」") : ("统一失败: " + LastError);
        }

        /// <summary>程序自己刚把默认切回物理设备后，同步更新"子进程读数"，避免下一拍拿旧核实值再切一次。</summary>
        public static void NoteExternalDefaultName(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            LastExternalDefaultName = name;
            System.Threading.Interlocked.Exchange(ref _extNameAt, Environment.TickCount64);
        }

        /// <summary>这台输出设备现在还在不在（插拔过的设备会从活动列表里消失）。</summary>
        public static bool OutputExists(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var e in List(EDataFlow.eRender))
                if (string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>按友好名（子串匹配，忽略大小写）找端点。</summary>
        public static AudioEndpoint FindByName(EDataFlow flow, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var all = List(flow);

            // 同名"影子设备"很常见（驱动会为一个物理设备注册多个端点，名字一模一样）。
            // 这时候必须优先返回"当前就是默认"的那台，否则会把默认设备切到一个看不见的影子上，
            // 表现为「设置默认输出失败」但读回来 ID 又是对的。
            string curId = GetDefaultId(flow, ERole.eConsole);
            AudioEndpoint firstSame = null;
            foreach (var e in all)
            {
                if (!string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(curId) && string.Equals(e.Id, curId, StringComparison.OrdinalIgnoreCase))
                    return e;
                if (firstSame == null) firstSame = e;
            }
            if (firstSame != null) return firstSame;
            foreach (var e in all)
                if (e.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return e;
            // 反过来：配置里的名字更长时，用端点名做子串
            foreach (var e in all)
                if (name.IndexOf(e.Name, StringComparison.OrdinalIgnoreCase) >= 0) return e;
            return null;
        }
    }
}
