using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace AudioMon3tr
{
    /// <summary>
    /// 一个已打开的「花再 Halo PixelBar」HID 设备（命令通道）。
    ///
    /// 设备识别条件（实机确认，见 工作记录-逆向全过程.md §7）：
    ///   VendorID  = 0x2D99（EDIFIER / 花再）
    ///   UsagePage = 0xFF14（65300，厂商自定义命令通道）
    ///   Usage     = 1
    /// 注意：同一个音响会同时暴露多个 HID 接口（MI_04 下还有 COL01/COL02 等），
    /// 只有 usage_page=0xFF14 &amp;&amp; usage=1 这一个才是 2F BB/2E AA 协议通道，必须校验。
    ///
    /// 线程模型：本类只做同步 IO，所有公开方法都应在后台线程调用，绝不用于 UI 线程。
    ///   - 单次 ReadReports 最长 2000ms（内部按 150ms 分片轮询）；
    ///   - 单次 WriteFrame 最长约 1000ms；
    ///   - 同一句柄的读/写用同一把锁串行化（HID 的读写必须成对有序）。
    ///
    /// 写帧长度由 HidP 的 OutputReportByteLength 决定（本机实测为 64：无 report id，直接写 64 字节裸帧；
    /// 若某机型描述符报 65，则自动补 [0x00] + 64 字节）。
    /// 这是历史踩坑点（实机复核）：本机加 0x00 前缀会 WriteFile 失败（Win32 错误 87 参数错误），
    /// 必须写 64 字节原始帧设备才应答；反向记录 §7.2 与实机一致，任务书里的“必须 65 字节”对本机不成立。
    /// </summary>
    public sealed class PixelBarDevice : IDisposable
    {
        // ------------------------------------------------------------------
        // 设备常量
        // ------------------------------------------------------------------
        private const ushort PixelBarVid = 0x2D99;
        private const ushort PixelBarUsagePage = 0xFF14;   // 65300
        private const ushort PixelBarUsage = 1;

        /// <summary>HID 命令通道的接口类 GUID（HID 标准 GUID_DEVINTERFACE_HID）：
        /// 4D1E55B2-F16F-11CF-88CB-001111000030。</summary>
        private static readonly Guid HidInterfaceGuid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");

        private const int HIDP_STATUS_SUCCESS = 0x00110000;   // HidP_GetCaps 成功返回值

        // ------------------------------------------------------------------
        // Win32 常量
        // ------------------------------------------------------------------
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;

        private const int DIGCF_PRESENT = 0x02;
        private const int DIGCF_DEVICEINTERFACE = 0x10;

        private const int ERROR_IO_PENDING = 997;
        private const int ERROR_OPERATION_ABORTED = 995;
        private const int ERROR_NO_MORE_ITEMS = 259;

        private const uint WAIT_OBJECT_0 = 0;
        private const uint WAIT_TIMEOUT = 0x102;

        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);

        /// <summary>单次读分片的等待时间（与 Python 参考实现的 read(..., 150) 一致）。</summary>
        private const int ReadSliceMs = 150;
        /// <summary>ReadReports 窗口上限，保证任何一次调用都不超过 2 秒（不阻塞 UI 的硬要求）。</summary>
        private const int MaxReadWindowMs = 2000;
        /// <summary>单次写等待上限。</summary>
        private const int WriteTimeoutMs = 1000;
        /// <summary>CancelIo 之后等待完成事件的上限。</summary>
        private const int CancelWaitMs = 200;

        // ------------------------------------------------------------------
        // 设备字段
        // ------------------------------------------------------------------
        private ushort _productId;
        private ushort _vendorId;
        private string _path = "";
        private string _productName = "";
        private string _serialNumber = "";

        private IntPtr _handle = InvalidHandleValue;
        private IntPtr _readEvent = IntPtr.Zero;
        private IntPtr _writeEvent = IntPtr.Zero;

        /// <summary>非托管 OVERLAPPED 内存：必须固定地址，I/O 完成时内核会回写这里。</summary>
        private IntPtr _ovReadPtr = IntPtr.Zero;
        private IntPtr _ovWritePtr = IntPtr.Zero;
        /// <summary>非托管读缓冲：重叠读挂起期间缓冲区必须保持稳定地址。</summary>
        private IntPtr _readBufPtr = IntPtr.Zero;
        private int _readBufCapacity;
        private int _inputReportLen = 65;
        private int _capsInputReportLen = 65;
        private int _capsOutputReportLen = 64;
        /// <summary>非托管写缓冲（65 字节）。</summary>
        private IntPtr _writeBufPtr = IntPtr.Zero;
        private int _writeBufCapacity;
        private int _outputReportLen = 65;

        private readonly object _ioLock = new object();
        private bool _disposed;

        private static volatile string _lastError = "";

        // ------------------------------------------------------------------
        // 公开属性
        // ------------------------------------------------------------------

        /// <summary>设备的产品 ID（本机 PixelBar 为 0xA160）。</summary>
        public ushort ProductId { get { return _productId; } }

        /// <summary>设备接口路径（SetupDiGetDeviceInterfaceDetail 返回的 \\?\hid#vid_2d99... 路径）。</summary>
        public string Path { get { return _path; } }

        /// <summary>HidD_GetProductString 读到的产品名；失败时为 ""。</summary>
        public string ProductName { get { return _productName; } }

        /// <summary>HidD_GetSerialNumberString 读到的序列号；失败时为 ""。</summary>
        public string SerialNumber { get { return _serialNumber; } }

        /// <summary>HID 描述符声明的输入报文长度（含 report id；本机实测 65）。</summary>
        public int InputReportByteLength { get { return _capsInputReportLen; } }

        /// <summary>HID 描述符声明的输出报文长度（含 report id；本机实测 64，即无 report id，写 64 字节裸帧）。</summary>
        public int OutputReportByteLength { get { return _capsOutputReportLen; } }

        /// <summary>
        /// 最近一次查找/打开/读/写失败的原因（中文，含 Win32 错误码）；成功时为 ""。
        /// 这是静态属性，因为 Find() 是静态入口，失败时还没有实例可挂错误信息。
        /// </summary>
        public static string LastError { get { return _lastError; } private set { _lastError = value; } }

        // ------------------------------------------------------------------
        // 构造 / 释放
        // ------------------------------------------------------------------

        private PixelBarDevice(IntPtr handle, string path, ushort productId, ushort vendorId,
                               string productName, string serialNumber, HIDP_CAPS caps)
        {
            _handle = handle;
            _path = path == null ? "" : path;
            _productId = productId;
            _vendorId = vendorId;
            _productName = productName == null ? "" : productName;
            _serialNumber = serialNumber == null ? "" : serialNumber;

            // 输入报文长度是“含 report id”的字节数（本机为 65）。读缓冲至少 65 字节。
            _inputReportLen = caps.InputReportByteLength >= 65 ? caps.InputReportByteLength : 65;
            _readBufCapacity = _inputReportLen;
            _outputReportLen = caps.OutputReportByteLength > 0 ? caps.OutputReportByteLength : 64;
            // 写缓冲容量取输出报文长度和 65 的较大者（部分机型是 64 字节裸帧，部分要 [0x00]+64）
            _writeBufCapacity = _outputReportLen > 65 ? _outputReportLen : 65;

            _readBufPtr = Marshal.AllocHGlobal(_readBufCapacity);
            _writeBufPtr = Marshal.AllocHGlobal(_writeBufCapacity);
            _ovReadPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(OVERLAPPED)));
            _ovWritePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(OVERLAPPED)));
            _readEvent = CreateEvent(IntPtr.Zero, true, false, null);
            _writeEvent = CreateEvent(IntPtr.Zero, true, false, null);
            if (_readEvent == IntPtr.Zero || _writeEvent == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                LastError = "CreateEvent 创建重叠 I/O 事件失败（Win32 错误 " + err + "：" +
                            DescribeWin32(err) + "）";
                Dispose();
                throw new InvalidOperationException(LastError);
            }
        }

        /// <summary>释放 HID 句柄、事件和非托管缓冲。可重复调用。</summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_ioLock) { DisposeCore(); }
            }
            else
            {
                DisposeCore();   // 终结器：对象已不可达，不可能还有调用在进行中
            }
        }

        private void DisposeCore()
        {
            if (_disposed) return;
            _disposed = true;

            if (_handle != InvalidHandleValue)
            {
                try { CancelIo(_handle); } catch { }
                try { CloseHandle(_handle); } catch { }
                _handle = InvalidHandleValue;
            }
            if (_readEvent != IntPtr.Zero)
            {
                try { CloseHandle(_readEvent); } catch { }
                _readEvent = IntPtr.Zero;
            }
            if (_writeEvent != IntPtr.Zero)
            {
                try { CloseHandle(_writeEvent); } catch { }
                _writeEvent = IntPtr.Zero;
            }
            if (_readBufPtr != IntPtr.Zero) { try { Marshal.FreeHGlobal(_readBufPtr); } catch { } _readBufPtr = IntPtr.Zero; }
            if (_writeBufPtr != IntPtr.Zero) { try { Marshal.FreeHGlobal(_writeBufPtr); } catch { } _writeBufPtr = IntPtr.Zero; }
            if (_ovReadPtr != IntPtr.Zero) { try { Marshal.FreeHGlobal(_ovReadPtr); } catch { } _ovReadPtr = IntPtr.Zero; }
            if (_ovWritePtr != IntPtr.Zero) { try { Marshal.FreeHGlobal(_ovWritePtr); } catch { } _ovWritePtr = IntPtr.Zero; }
        }

        // ------------------------------------------------------------------
        // 枚举 / 打开
        // ------------------------------------------------------------------

        /// <summary>
        /// 查找并打开第一个可用的 PixelBar 命令通道。
        /// 找不到或全部打开失败时返回 null，原因写在 <see cref="LastError"/>。
        /// 遍历所有 HID 接口：先校验 VID=0x2D99，再校验 usage_page=0xFF14 且 usage=1；
        /// 多个匹配时取第一个能成功打开的（同型号设备可能同时插多个）。
        /// </summary>
        public static PixelBarDevice Find()
        {
            LastError = "";
            Guid hidGuid = HidInterfaceGuid;
            IntPtr devInfoSet = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero,
                                                    DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfoSet == InvalidHandleValue)
            {
                int err = Marshal.GetLastWin32Error();
                LastError = "SetupDiGetClassDevs 枚举 HID 接口失败（Win32 错误 " + err + "：" +
                            DescribeWin32(err) + "）";
                return null;
            }

            int enumerated = 0;
            string lastReason = "";
            try
            {
                SP_DEVICE_INTERFACE_DATA ifData = new SP_DEVICE_INTERFACE_DATA();
                ifData.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));

                for (int index = 0; ; index++)
                {
                    ifData.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(devInfoSet, IntPtr.Zero, ref hidGuid, index, ref ifData))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != ERROR_NO_MORE_ITEMS && enumerated == 0)
                        {
                            lastReason = "SetupDiEnumDeviceInterfaces 在第 " + index +
                                         " 项失败（Win32 错误 " + err + "：" + DescribeWin32(err) + "）";
                        }
                        break;
                    }
                    enumerated++;

                    string path = GetDevicePath(devInfoSet, ref ifData, ref lastReason);
                    if (path == null) continue;

                    PixelBarDevice dev = TryOpen(path, ref lastReason);
                    if (dev != null)
                    {
                        LastError = "";
                        return dev;
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(devInfoSet);
            }

            LastError = "未找到花再 Halo PixelBar 命令通道（已枚举 " + enumerated +
                        " 个 HID 接口；条件 VID=0x2D99 且 usage_page=0xFF14 且 usage=1）";
            if (!string.IsNullOrEmpty(lastReason)) LastError += "；最后一次失败：" + lastReason;
            return null;
        }

        /// <summary>
        /// 取某个接口的 DevicePath。SP_DEVICE_INTERFACE_DETAIL_DATA 的 cbSize 在 x64 是 8、
        /// x86 是 6（4 字节 DWORD + 2 字节对齐的 WCHAR[1]），路径字符串紧跟在 cbSize 后面（+4）。
        /// </summary>
        private static string GetDevicePath(IntPtr devInfoSet, ref SP_DEVICE_INTERFACE_DATA ifData, ref string reason)
        {
            int required = 0;
            SetupDiGetDeviceInterfaceDetail(devInfoSet, ref ifData, IntPtr.Zero, 0, out required, IntPtr.Zero);
            int err = Marshal.GetLastWin32Error();
            if (required <= 0)
            {
                reason = "SetupDiGetDeviceInterfaceDetail 取所需长度失败（Win32 错误 " + err + "：" +
                         DescribeWin32(err) + "）";
                return null;
            }

            IntPtr detail = IntPtr.Zero;
            try
            {
                detail = Marshal.AllocHGlobal(required);
                Marshal.WriteInt32(detail, 0, IntPtr.Size == 8 ? 8 : 6);
                int got = 0;
                if (!SetupDiGetDeviceInterfaceDetail(devInfoSet, ref ifData, detail, required, out got, IntPtr.Zero))
                {
                    int e2 = Marshal.GetLastWin32Error();
                    reason = "SetupDiGetDeviceInterfaceDetail 取路径失败（Win32 错误 " + e2 + "：" +
                             DescribeWin32(e2) + "）";
                    return null;
                }
                return Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4));
            }
            finally
            {
                if (detail != IntPtr.Zero) Marshal.FreeHGlobal(detail);
            }
        }

        /// <summary>
        /// 尝试打开一个 HID 接口并校验它是不是 PixelBar 命令通道。
        /// 返回 null 表示不是目标设备（原因写进 reason），返回实例表示打开成功。
        /// </summary>
        private static PixelBarDevice TryOpen(string path, ref string reason)
        {
            IntPtr handle = CreateFile(path,
                                       GENERIC_READ | GENERIC_WRITE,
                                       FILE_SHARE_READ | FILE_SHARE_WRITE,
                                       IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (handle == InvalidHandleValue)
            {
                int err = Marshal.GetLastWin32Error();
                reason = "CreateFile 打开失败（Win32 错误 " + err + "：" + DescribeWin32(err) +
                         "）；路径 " + path;
                return null;
            }

            bool success = false;
            try
            {
                // 1) 校验 VID
                HIDD_ATTRIBUTES attr = new HIDD_ATTRIBUTES();
                attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                if (!HidD_GetAttributes(handle, ref attr))
                {
                    int err = Marshal.GetLastWin32Error();
                    reason = "HidD_GetAttributes 失败（Win32 错误 " + err + "：" + DescribeWin32(err) + "）" +
                             "；路径 " + path;
                    return null;
                }
                if (attr.VendorID != PixelBarVid)
                {
                    reason = "VID=0x" + attr.VendorID.ToString("X4") + " 不是 0x2D99；路径 " + path;
                    return null;
                }

                // 2) 校验 usage_page / usage（只有命令通道才是 0xFF14 / 1）
                HIDP_CAPS caps = new HIDP_CAPS();
                IntPtr preparsed = IntPtr.Zero;
                if (!HidD_GetPreparsedData(handle, out preparsed))
                {
                    int err = Marshal.GetLastWin32Error();
                    reason = "HidD_GetPreparsedData 失败（Win32 错误 " + err + "：" + DescribeWin32(err) + "）" +
                             "；路径 " + path;
                    return null;
                }
                try
                {
                    int status = HidP_GetCaps(preparsed, ref caps);
                    if (status != HIDP_STATUS_SUCCESS)
                    {
                        reason = "HidP_GetCaps 失败（NTSTATUS 0x" + status.ToString("X8") + "）；路径 " + path;
                        return null;
                    }
                }
                finally
                {
                    HidD_FreePreparsedData(preparsed);
                }
                if (caps.UsagePage != PixelBarUsagePage || caps.Usage != PixelBarUsage)
                {
                    reason = "usage_page=0x" + caps.UsagePage.ToString("X4") + " usage=" + caps.Usage +
                             "（不是 0xFF14/1 命令通道）；路径 " + path;
                    return null;
                }

                // 3) 读产品名/序列号（失败不算致命，给空串）
                string product = ReadHidString(handle, true);
                string serial = ReadHidString(handle, false);

                PixelBarDevice dev = new PixelBarDevice(handle, path, attr.ProductID, attr.VendorID,
                                                        product, serial, caps);
                success = true;   // 句柄所有权移交给实例，finally 不再关闭
                return dev;
            }
            finally
            {
                if (!success) CloseHandle(handle);
            }
        }

        /// <summary>HidD_GetProductString / HidD_GetSerialNumberString；失败返回 ""。</summary>
        private static string ReadHidString(IntPtr handle, bool product)
        {
            StringBuilder sb = new StringBuilder(128);
            uint bytes = (uint)(sb.Capacity * 2);   // 参数是字节数
            bool ok = product
                ? HidD_GetProductString(handle, sb, bytes)
                : HidD_GetSerialNumberString(handle, sb, bytes);
            if (!ok || sb.Length <= 0) return "";
            return sb.ToString();
        }

        // ------------------------------------------------------------------
        // 写
        // ------------------------------------------------------------------

        /// <summary>
        /// 写一帧（64 字节协议帧，见 PixelBarProtocol.BuildFrame）。
        /// 写长度按设备描述符的 OutputReportByteLength 决定：
        ///   - 本机 PixelBar 为 64（无 report id），直接写 64 字节裸帧；
        ///   - 若描述符为 65（带 report id），自动在帧前补 0x00 变成 65 字节。
        /// 实机踩坑：本机写 65 字节（[0x00]+帧）会失败并返回 Win32 错误 87（参数错误），设备完全不应答。
        /// 写失败不抛异常（避免拖垮调用方的后台调度），原因写到 <see cref="LastError"/>；
        /// 只有参数错误和实例已释放才抛异常。
        /// </summary>
        public void WriteFrame(byte[] frame64)
        {
            if (frame64 == null) throw new ArgumentNullException("frame64");
            if (frame64.Length != PixelBarProtocol.MaxSend)
                throw new ArgumentException("frame64 必须是 " + PixelBarProtocol.MaxSend + " 字节（实际 " +
                                            frame64.Length + " 字节）", "frame64");

            byte[] buffer;
            if (_outputReportLen > PixelBarProtocol.MaxSend)
            {
                // 设备要求带 report id：补 1 字节 0x00，共 65 字节
                buffer = new byte[65];
                buffer[0] = 0x00;
                Buffer.BlockCopy(frame64, 0, buffer, 1, 64);
            }
            else
            {
                // 无 report id：原样写 64 字节（本机走这条分支）
                buffer = frame64;
            }

            lock (_ioLock)
            {
                if (_disposed) throw new ObjectDisposedException("PixelBarDevice");
                WriteBufferLocked(buffer);
            }
        }

        /// <summary>
        /// 诊断用：原样写一个字节缓冲区（不做 report id 补位），用于对照实验
        /// （例如验证设备到底需要 64 字节还是 65 字节）。失败返回 false 并写 LastError。
        /// 不属于对外契约，Lead 的 UI/调度层不需要调用。
        /// </summary>
        public bool WriteRaw(byte[] buffer)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            lock (_ioLock)
            {
                if (_disposed) throw new ObjectDisposedException("PixelBarDevice");
                return WriteBufferLocked(buffer);
            }
        }

        private bool WriteBufferLocked(byte[] buffer)
        {
            if (_handle == InvalidHandleValue)
            {
                LastError = "设备句柄已关闭，无法写入";
                return false;
            }
            if (buffer.Length > _writeBufCapacity)
            {
                LastError = "写缓冲 " + buffer.Length + " 字节超过上限 " + _writeBufCapacity + " 字节";
                return false;
            }

            Marshal.Copy(buffer, 0, _writeBufPtr, buffer.Length);

            // 每次 I/O 前重置事件与 OVERLAPPED（重叠结构必须在非托管内存里保持稳定地址）
            ResetEvent(_writeEvent);
            OVERLAPPED ov = new OVERLAPPED();
            ov.hEvent = _writeEvent;
            Marshal.StructureToPtr(ov, _ovWritePtr, false);

            uint written = 0;
            bool ok = WriteFile(_handle, _writeBufPtr, (uint)buffer.Length, out written, _ovWritePtr);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                {
                    LastError = "WriteFile 失败（Win32 错误 " + err + "：" + DescribeWin32(err) + "）";
                    return false;
                }
                uint wait = WaitForSingleObject(_writeEvent, WriteTimeoutMs);
                if (wait != WAIT_OBJECT_0)
                {
                    CancelIo(_handle);
                    WaitForSingleObject(_writeEvent, CancelWaitMs);
                    ResetEvent(_writeEvent);
                    LastError = "写超时（" + WriteTimeoutMs + "ms 内设备未完成写操作）";
                    return false;
                }
                uint transferred = 0;
                if (!GetOverlappedResult(_handle, _ovWritePtr, out transferred, false))
                {
                    int e2 = Marshal.GetLastWin32Error();
                    ResetEvent(_writeEvent);
                    LastError = "写操作完成但 GetOverlappedResult 失败（Win32 错误 " + e2 + "：" +
                                DescribeWin32(e2) + "）";
                    return false;
                }
                written = transferred;
            }
            ResetEvent(_writeEvent);

            if (written != buffer.Length)
            {
                LastError = "实际写入 " + written + " 字节，期望 " + buffer.Length + " 字节";
                return false;
            }
            LastError = "";   // 成功时清掉上一次的失败信息
            return true;
        }

        // ------------------------------------------------------------------
        // 读
        // ------------------------------------------------------------------

        /// <summary>
        /// 在指定时间窗口内轮询读取设备上报，返回窗口内所有 2F BB（下行应答）与 2E AA 帧，
        /// 同时也包括非请求上报（Cmd=0xC9 设备名 / 0xC8 MAC / 0xC6 / 0xEE / 0x66 等）。
        ///
        /// 实现要点：
        ///   - 同步等待，内部按 150ms 分片，窗口上限 2000ms（任何一次调用都不超过 2 秒）；
        ///   - ReadFile 用 OVERLAPPED + 手动重置事件实现毫秒级超时，超时后 CancelIo 再复用缓冲；
        ///   - 缓冲区第 0 字节可能是 report id（0x00），所以帧起点按 0 或 1 两处探测。
        /// 本方法应在后台线程调用。
        /// </summary>
        public List<PixelBarReport> ReadReports(int milliseconds)
        {
            List<PixelBarReport> reports = new List<PixelBarReport>();
            if (milliseconds <= 0) return reports;
            if (milliseconds > MaxReadWindowMs) milliseconds = MaxReadWindowMs;

            lock (_ioLock)
            {
                if (_disposed) throw new ObjectDisposedException("PixelBarDevice");
                if (_handle == InvalidHandleValue)
                {
                    LastError = "设备句柄已关闭，无法读取";
                    return reports;
                }

                long deadline = Environment.TickCount64 + milliseconds;
                while (true)
                {
                    long remain = deadline - Environment.TickCount64;
                    if (remain <= 0) break;
                    int slice = (int)Math.Min(ReadSliceMs, remain);

                    int got = ReadOnceLocked(slice);
                    if (got < 0) break;          // 硬错误（设备被拔掉等），LastError 已写
                    if (got > 0)
                    {
                        byte[] data = new byte[got];
                        Marshal.Copy(_readBufPtr, data, 0, got);
                        ParseReports(data, got, reports);
                    }
                    // got == 0 表示本片超时，继续轮询直到窗口结束（与 Python 的 device.read(...,150) 一致）
                }
            }
            return reports;
        }

        /// <summary>
        /// 读一片。返回 &gt;0 表示读到字节数，0 表示本片超时无数据，-1 表示硬错误。
        /// 调用方必须持有 _ioLock。
        /// </summary>
        private int ReadOnceLocked(int timeoutMs)
        {
            ResetEvent(_readEvent);
            OVERLAPPED ov = new OVERLAPPED();
            ov.hEvent = _readEvent;
            Marshal.StructureToPtr(ov, _ovReadPtr, false);

            uint read = 0;
            bool ok = ReadFile(_handle, _readBufPtr, (uint)_readBufCapacity, out read, _ovReadPtr);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                {
                    LastError = "ReadFile 失败（Win32 错误 " + err + "：" + DescribeWin32(err) + "）";
                    return -1;
                }

                uint wait = WaitForSingleObject(_readEvent, (uint)timeoutMs);
                if (wait == WAIT_TIMEOUT)
                {
                    // 取消这一片挂起的读；必须等事件回来才能复用缓冲区
                    CancelIo(_handle);
                    WaitForSingleObject(_readEvent, CancelWaitMs);
                    ResetEvent(_readEvent);
                    return 0;
                }
                if (wait != WAIT_OBJECT_0)
                {
                    LastError = "等待读完成事件失败（WaitForSingleObject 返回 0x" + wait.ToString("X8") + "）";
                    CancelIo(_handle);
                    WaitForSingleObject(_readEvent, CancelWaitMs);
                    ResetEvent(_readEvent);
                    return -1;
                }

                uint transferred = 0;
                if (!GetOverlappedResult(_handle, _ovReadPtr, out transferred, false))
                {
                    int e2 = Marshal.GetLastWin32Error();
                    ResetEvent(_readEvent);
                    if (e2 == ERROR_OPERATION_ABORTED) return 0;   // 刚被取消的读
                    LastError = "读操作完成但 GetOverlappedResult 失败（Win32 错误 " + e2 + "：" +
                                DescribeWin32(e2) + "）";
                    return -1;
                }
                read = transferred;
            }
            ResetEvent(_readEvent);
            return (int)read;
        }

        /// <summary>
        /// 解析一包上报。帧起点探测 0 或 1（第 0 字节可能是 report id）：
        ///   下行：[0]=0x2F [1]=0xBB [2]=dev [3]=cmd [4..5]=len(大端) [6..]=payload
        /// 也兼容上行回显 2E AA（Python 参考实现同样两种都收）。
        /// </summary>
        private static void ParseReports(byte[] buf, int count, List<PixelBarReport> reports)
        {
            int off = -1;
            for (int o = 0; o <= 1; o++)
            {
                if (o + 6 > count) break;
                if ((buf[o] == 0x2F || buf[o] == 0x2E) && (buf[o + 1] == 0xBB || buf[o + 1] == 0xAA))
                {
                    off = o;
                    break;
                }
            }
            if (off < 0) return;

            int len = (buf[off + 4] << 8) | buf[off + 5];
            int avail = count - (off + 6);
            if (avail < 0) return;
            if (len > avail) len = avail;   // 防越界；Python 切片行为相同

            byte[] payload = new byte[len];
            if (len > 0) Buffer.BlockCopy(buf, off + 6, payload, 0, len);

            PixelBarReport report = new PixelBarReport();
            report.Cmd = buf[off + 3];
            report.Payload = payload;
            reports.Add(report);
        }

        // ------------------------------------------------------------------
        // Win32 辅助
        // ------------------------------------------------------------------

        private static string DescribeWin32(int code)
        {
            try
            {
                return new System.ComponentModel.Win32Exception(code).Message;
            }
            catch
            {
                return "未知错误";
            }
        }

        // ------------------------------------------------------------------
        // P/Invoke：hid.dll
        // ------------------------------------------------------------------
        // 注意：HidD_* 的返回值是 1 字节 BOOLEAN，必须用 U1 marshal 才不会读脏高位。

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        /// <summary>返回 NTSTATUS，成功为 0x00110000（HIDP_STATUS_SUCCESS）。</summary>
        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr preparsedData, ref HIDP_CAPS capabilities);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetProductString(IntPtr hidDeviceObject, StringBuilder buffer,
                                                         uint bufferLengthInBytes);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetSerialNumberString(IntPtr hidDeviceObject, StringBuilder buffer,
                                                              uint bufferLengthInBytes);

        // ------------------------------------------------------------------
        // P/Invoke：setupapi.dll
        // ------------------------------------------------------------------

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator,
                                                         IntPtr hwndParent, int flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData,
                                                               ref Guid interfaceClassGuid, int memberIndex,
                                                               ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet,
                                                                   ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
                                                                   IntPtr deviceInterfaceDetailData,
                                                                   int deviceInterfaceDetailDataSize,
                                                                   out int requiredSize,
                                                                   IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        // ------------------------------------------------------------------
        // P/Invoke：kernel32.dll（所有重叠操作都用非托管 OVERLAPPED/缓冲区，地址稳定）
        // ------------------------------------------------------------------

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(string fileName, uint desiredAccess, uint shareMode,
                                                IntPtr securityAttributes, uint creationDisposition,
                                                uint flagsAndAttributes, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReadFile(IntPtr file, IntPtr buffer, uint numberOfBytesToRead,
                                            out uint numberOfBytesRead, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WriteFile(IntPtr file, IntPtr buffer, uint numberOfBytesToWrite,
                                             out uint numberOfBytesWritten, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetOverlappedResult(IntPtr file, IntPtr overlapped,
                                                       out uint numberOfBytesTransferred, bool wait);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CancelIo(IntPtr file);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateEvent(IntPtr eventAttributes,
                                                 [MarshalAs(UnmanagedType.Bool)] bool manualReset,
                                                 [MarshalAs(UnmanagedType.Bool)] bool initialState,
                                                 string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ResetEvent(IntPtr eventHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        // ------------------------------------------------------------------
        // 与 Win32 对应的结构体
        // ------------------------------------------------------------------

        /// <summary>SP_DEVICE_INTERFACE_DATA（setupapi.h）。</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        /// <summary>HIDD_ATTRIBUTES（hidsdi.h）：Size 必须先填结构体大小。</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        /// <summary>
        /// HIDP_CAPS（hidpi.h）。真实结构体 64 字节，我们只需要前 5 个字段
        /// （Usage/UsagePage/InputReportByteLength/OutputReportByteLength/FeatureReportByteLength），
        /// 用 Size=64 声明保证 HidP_GetCaps 写入时不越界，其余字段不读。
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Size = 64)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
        }

        /// <summary>
        /// OVERLAPPED（winbase.h）。只用 hEvent 字段；Internal/InternalHigh 置零由内核回写，
        /// 所以结构体必须放在非托管内存里（字段顺序见内核 ABI，x64 共 32 字节）。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct OVERLAPPED
        {
            public IntPtr Internal;
            public IntPtr InternalHigh;
            public int Offset;
            public int OffsetHigh;
            public IntPtr hEvent;
        }
    }
}
