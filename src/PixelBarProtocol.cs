using System;
using System.Security.Cryptography;

namespace AudioMon3tr
{
    /// <summary>
    /// 设备上报帧（下行 2F BB …）解析结果：命令字 + 载荷。
    /// Payload 不含帧头、长度字段和 CRC，长度由帧内 lenH/lenL 决定。
    /// </summary>
    public struct PixelBarReport
    {
        /// <summary>命令字。应答时与请求 cmd 相同（0x65/0xD8/0x77/0xE7/0xE8…），
        /// 也用于区分非请求上报：0xC9=设备名、0xC8=MAC、0xC6=状态、0xEE=像素屏状态、0x66=显示刷新。</summary>
        public byte Cmd;

        /// <summary>载荷字节（可能为 0 长度数组）。</summary>
        public byte[] Payload;
    }

    /// <summary>
    /// 花再 Halo PixelBar（EDIFIER / 漫步者系列，VID=0x2D99）的 HID 帧协议（纯算法层，不碰设备）。
    ///
    /// 帧格式（静态逆向 + 实机验证，见 工作记录-逆向全过程.md §6）：
    ///   上行 App→设备：2E AA EC &lt;cmd&gt; &lt;lenH&gt; &lt;lenL&gt; &lt;payload…&gt; &lt;crc&gt;，补 0 到 64 字节
    ///   下行 设备→App：2F BB EC &lt;cmd&gt; &lt;lenH&gt; &lt;lenL&gt; &lt;payload…&gt; &lt;crc&gt;
    ///   dev 固定 0xEC；len 是 payload 加密后的长度（大端 16 位）；
    ///   crc = (从第 2 个字节 0xAA 起、到 CRC 之前的全部字节之和) &amp; 0xFF。
    ///
    /// 加密方式由 CM_65 应答 payload[1] 决定：
    ///   0x00 明文；0x10 逐字节 ^0xA5；0x30 逐字节按位取反；0x31 见 <see cref="BuildFrame"/> 与 DeriveXteaKey。
    /// 本机 PixelBar 实测为 0x00（明文），0x31 仅 0x31 机型需要。
    /// </summary>
    public static class PixelBarProtocol
    {
        /// <summary>帧里的设备类型字节（dev）。</summary>
        public const byte DevType = 0xEC;

        /// <summary>HID 报文长度（不含 report id；写设备时再加 1 字节 0x00 前缀）。</summary>
        public const int MaxSend = 64;

        private const byte Header0 = 0x2E;   // 上行帧第 1 字节
        private const byte Header1 = 0xAA;   // 上行帧第 2 字节
        private const int HeaderLen = 6;     // 2E AA dev cmd lenH lenL
        private const int CrcLen = 1;

        /// <summary>
        /// 构造一帧 64 字节的上行帧（不足补 0）。
        /// </summary>
        /// <param name="cmd">命令字，例如 0x65/0xD8/0x77/0xE7/0xE8。</param>
        /// <param name="payload">明文载荷。null 视为空载荷。</param>
        /// <param name="encType">加密方式：0x00 明文、0x10 ^0xA5、0x30 取反、0x31 XTEA。</param>
        /// <param name="xteaKey">encType=0x31 时必填：<see cref="DeriveXteaKey"/> 的 4 个 uint 密钥。</param>
        /// <returns>固定 64 字节，可直接交给 <c>PixelBarDevice.WriteFrame</c>。</returns>
        public static byte[] BuildFrame(byte cmd, byte[] payload, byte encType = 0, uint[] xteaKey = null)
        {
            if (payload == null) payload = new byte[0];

            // 1) 先按加密方式处理载荷。长度字段写的是“加密后”的长度（与 Python 参考实现一致）。
            byte[] body = EncryptPayload(payload, encType, xteaKey);

            int total = HeaderLen + body.Length + CrcLen;
            if (total > MaxSend)
            {
                throw new ArgumentException(
                    "帧超过 " + MaxSend + " 字节（明文 " + payload.Length + " 字节，加密后 " +
                    body.Length + " 字节，共 " + total + " 字节）");
            }

            byte[] frame = new byte[MaxSend];   // 默认全 0，天然完成“补 0 到 64”
            frame[0] = Header0;
            frame[1] = Header1;
            frame[2] = DevType;
            frame[3] = cmd;
            frame[4] = (byte)((body.Length >> 8) & 0xFF);   // lenH
            frame[5] = (byte)(body.Length & 0xFF);          // lenL
            Buffer.BlockCopy(body, 0, frame, HeaderLen, body.Length);

            // 2) CRC：从第 2 个字节（0xAA）起求和，不含第一个 0x2E，也不含 CRC 自己。
            int sum = 0;
            for (int i = 1; i < HeaderLen + body.Length; i++) sum += frame[i];
            frame[HeaderLen + body.Length] = (byte)(sum & 0xFF);
            return frame;
        }

        /// <summary>
        /// 推导 0x31 机型的 XTEA 密钥（照抄 App 的 get_encryption31_crypto）。
        ///
        /// service_uuid（明文，被加密的数据）= "4809{pid:X}-1a48-11e9-ab14-d663bd873d93" 去掉 '-' 的 16 字节；
        /// search_uuid （当 AES key）        = "0000{vid:X}-0000-1000-8000-00805f9b34fb" 去掉 '-' 的 16 字节；
        /// AES-128-CBC、无 padding、只加密 1 块，IV=00112233445566778899aabbccddeeff；
        /// 密文按大端拆成 4 个 uint 就是 XTEA 密钥。
        /// 注意参数顺序是 (pid, vid)：Python 里是 product_id 在前、vendor_id 在后。
        /// </summary>
        public static uint[] DeriveXteaKey(ushort pid, ushort vid)
        {
            // 与 Python 的 %X 一致（不补前导 0）；正常 16 位 PID/VID 拼出来正好 32 个 hex 字符。
            string serviceHex = ("4809" + pid.ToString("X") + "1a4811e9ab14d663bd873d93").ToLowerInvariant();
            string searchHex = ("0000" + vid.ToString("X") + "00001000800000805f9b34fb").ToLowerInvariant();
            if (serviceHex.Length != 32 || searchHex.Length != 32)
            {
                throw new ArgumentException(
                    "PID/VID 拼出的 UUID 不是 16 字节（pid=0x" + pid.ToString("X4") +
                    " vid=0x" + vid.ToString("X4") + "）");
            }

            byte[] serviceUuid = Convert.FromHexString(serviceHex);
            byte[] searchUuid = Convert.FromHexString(searchHex);
            byte[] iv = Convert.FromHexString("00112233445566778899aabbccddeeff");

            byte[] cipher;
            using (Aes aes = Aes.Create())
            {
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;      // App 侧就是单块无填充
                aes.Key = searchUuid;
                aes.IV = iv;
                using (ICryptoTransform enc = aes.CreateEncryptor())
                    cipher = enc.TransformFinalBlock(serviceUuid, 0, serviceUuid.Length);
            }

            uint[] key = new uint[4];
            for (int i = 0; i < 4; i++)
            {
                int o = i * 4;
                key[i] = ((uint)cipher[o] << 24) | ((uint)cipher[o + 1] << 16) |
                         ((uint)cipher[o + 2] << 8) | cipher[o + 3];
            }
            return key;
        }

        /// <summary>
        /// 按加密方式处理载荷（0x31 时先拼 [lenH,lenL]+payload 再补零到 8 的倍数）。
        /// 空载荷一律原样返回（与 Python 的 `if not payload: return payload` 一致）。
        /// </summary>
        internal static byte[] EncryptPayload(byte[] payload, byte encType, uint[] xteaKey)
        {
            if (payload == null || payload.Length == 0) return new byte[0];

            if (encType == 0x10)
            {
                byte[] o = new byte[payload.Length];
                for (int i = 0; i < payload.Length; i++) o[i] = (byte)(payload[i] ^ 0xA5);
                return o;
            }
            if (encType == 0x30)
            {
                byte[] o = new byte[payload.Length];
                for (int i = 0; i < payload.Length; i++) o[i] = (byte)(~payload[i]);
                return o;
            }
            if (encType == 0x31)
            {
                if (xteaKey == null || xteaKey.Length < 4)
                    throw new ArgumentException("encType=0x31 时必须提供 4 个 uint 的 XTEA 密钥（见 DeriveXteaKey）");

                // body = [lenH, lenL] + payload，再补 0 到 8 字节整数倍
                int raw = 2 + payload.Length;
                int padded = (raw + 7) / 8 * 8;
                byte[] body = new byte[padded];
                body[0] = (byte)((payload.Length >> 8) & 0xFF);
                body[1] = (byte)(payload.Length & 0xFF);
                Buffer.BlockCopy(payload, 0, body, 2, payload.Length);
                return XteaEncrypt(body, xteaKey);
            }
            // 0x00 及未知值：明文
            byte[] copy = new byte[payload.Length];
            Buffer.BlockCopy(payload, 0, copy, 0, payload.Length);
            return copy;
        }

        /// <summary>
        /// XTEA 加密（32 轮，delta=0x9E3779B9），逐 8 字节大端处理，格式严格照抄 Python 的 tea_encrypt：
        ///   v0 += (((v1&lt;&lt;4) ^ (v1&gt;&gt;5)) + v1) ^ (s + key[s&amp;3]);  s += delta;
        ///   v1 += (((v0&lt;&lt;4) ^ (v0&gt;&gt;5)) + v0) ^ (s + key[(s&gt;&gt;11)&amp;3]);
        /// 所有加法都是 uint 自然回绕（相当于 Python 的 &amp; 0xFFFFFFFF）。
        /// </summary>
        private static byte[] XteaEncrypt(byte[] data, uint[] key)
        {
            if (data.Length % 8 != 0) throw new ArgumentException("XTEA 输入长度必须是 8 的倍数");
            const uint delta = 0x9E3779B9;
            byte[] outp = new byte[data.Length];
            unchecked
            {
                for (int i = 0; i < data.Length; i += 8)
                {
                    uint v0 = ReadUInt32Be(data, i);
                    uint v1 = ReadUInt32Be(data, i + 4);
                    uint s = 0;
                    for (int round = 0; round < 32; round++)
                    {
                        v0 += (((v1 << 4) ^ (v1 >> 5)) + v1) ^ (s + key[s & 3]);
                        s += delta;
                        v1 += (((v0 << 4) ^ (v0 >> 5)) + v0) ^ (s + key[(s >> 11) & 3]);
                    }
                    WriteUInt32Be(outp, i, v0);
                    WriteUInt32Be(outp, i + 4, v1);
                }
            }
            return outp;
        }

        private static uint ReadUInt32Be(byte[] b, int o)
        {
            return ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
        }

        private static void WriteUInt32Be(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24);
            b[o + 1] = (byte)(v >> 16);
            b[o + 2] = (byte)(v >> 8);
            b[o + 3] = (byte)v;
        }
    }

    /// <summary>
    /// 常用命令字（可选便利常量，不属于设备层必须实现的功能语义；
    /// 0x65/0xD8/0x77/0xE7/0xE8 的解析与调度由上层的同步层负责）。
    /// </summary>
    public static class PixelBarCmd
    {
        /// <summary>CM_65 基础信息：应答 payload = [协议版本, 加密方式, 单包上限高, 单包上限低]。</summary>
        public const byte BaseInfo = 0x65;

        /// <summary>CM_D8 功能位：应答 27 字节，payload[20] bit5=b20、payload[21] bit0=b21、payload[26] bit3=b26 决定校时变体。</summary>
        public const byte Feature = 0xD8;

        /// <summary>CM_77 校时：应答 payload[0] = 1 成功 / 0 失败 / 2 要求重发。</summary>
        public const byte Time = 0x77;

        /// <summary>CM_E7 文本通道查询：载荷 [source_id]，应答 [source_id, 文本上限, 每包字节数, 已存文本长度]。</summary>
        public const byte TextQuery = 0xE7;

        /// <summary>CM_E8 文本下发：载荷 [source_id, 文本总字节数] + 本片 UTF-8 字节。</summary>
        public const byte TextSet = 0xE8;
    }
}
