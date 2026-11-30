using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SealBox.Core
{
    /// <summary>加密方案。1 为兼容性最好的经典组合；2/3 为现代 AEAD（CNG 原生实现）。</summary>
    public enum CipherSuite : byte
    {
        AesCbcHmac = 1,          // AES-256-CBC + HMAC-SHA256（分块 Encrypt-then-MAC）
        Aes256Gcm = 2,           // AES-256-GCM（Windows 8 起，硬件加速）
        ChaCha20Poly1305 = 3     // ChaCha20-Poly1305（Windows 10 1709 起）
    }

    /// <summary>
    /// 通过 Windows CNG（bcrypt.dll）调用原生 AEAD。
    ///
    /// 为什么走原生：.NET Framework 没有 AesGcm / ChaCha20Poly1305 类型（.NET Core 3.0+ 才有），
    /// 自己用软件实现 GHASH / ChaCha 既不安全也不快。Windows 10 22H2 / Windows 11 的 CNG
    /// 都提供这两个算法且走硬件加速。
    ///
    /// 每个分块独立调用一次 BCryptEncrypt / BCryptDecrypt：
    ///   nonce = 12 字节（4 字节文件级随机前缀 + 8 字节分块序号大端）
    ///   aad   = 48 字节头部 ‖ 分块序号(8) ‖ 是否末块(1)
    ///   tag   = 16 字节，附在密文之后
    /// AEAD 标签因此天然覆盖头部与分块位置，语义与经典方案的 HMAC 完全一致。
    /// </summary>
    internal static class CngAead
    {
        public const int TagLength = 16;
        public const int NonceLength = 12;

        private const string AesAlgorithm = "AES";
        private const string ChaChaAlgorithm = "CHACHA20_POLY1305";
        private const string ChainingModeProperty = "ChainingMode";
        private const string AesGcmChainingMode = "ChainingModeGCM";

        private static readonly object ProbeLock = new object();
        private static int _gcmState;
        private static int _chachaState;

        public static bool IsAvailable(CipherSuite suite)
        {
            switch (suite)
            {
                case CipherSuite.AesCbcHmac: return true;
                case CipherSuite.Aes256Gcm: return Probe(ref _gcmState, CipherSuite.Aes256Gcm);
                case CipherSuite.ChaCha20Poly1305: return Probe(ref _chachaState, CipherSuite.ChaCha20Poly1305);
                default: return false;
            }
        }

        private static bool Probe(ref int state, CipherSuite suite)
        {
            lock (ProbeLock)
            {
                if (state == 1) return true;
                if (state == 2) return false;

                bool ok = false;
                try
                {
                    using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(suite, new byte[32]))
                    {
                        byte[] nonce = new byte[NonceLength];
                        byte[] aad = new byte[1];
                        byte[] plain = new byte[16];
                        byte[] output = new byte[16];
                        byte[] tag = new byte[TagLength];
                        cipher.Encrypt(nonce, aad, plain, 16, output, tag);

                        byte[] back = new byte[16];
                        int produced;
                        ok = cipher.TryDecrypt(nonce, aad, output, 16, back, tag, out produced)
                             && produced == 16
                             && CryptographicOperations.FixedTimeEquals(back, plain);
                    }
                }
                catch
                {
                    ok = false;
                }

                state = ok ? 1 : 2;
                return ok;
            }
        }

        /// <summary>标准向量 + 交叉验证自检。</summary>
        public static bool SelfTest(CipherSuite suite)
        {
            try
            {
                if (suite == CipherSuite.Aes256Gcm) return SelfTestGcm();
                if (suite == CipherSuite.ChaCha20Poly1305) return SelfTestChaCha();
                return false;
            }
            catch
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- AES-GCM 自检

        private static bool SelfTestGcm()
        {
            byte[] zeroKey128 = new byte[16];
            byte[] zeroNonce = new byte[12];
            byte[] plain = new byte[16];
            const string expectedCipherHex = "0388dace60b6a392f328c2b971b2fe78";
            const string expectedTagHex = "ab6e47d42cec13bdf53a67b21257bddf";
            int producedGuard;

            // 1) GCM 规范 Test Case 2：K=0^128, IV=0^96, P=0^128, A=ε
            byte[] cipher1 = new byte[16];
            byte[] tag1 = new byte[TagLength];
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.Aes256Gcm, zeroKey128))
            {
                cipher.Encrypt(zeroNonce, new byte[0], plain, 16, cipher1, tag1);
            }
            if (HexOf(cipher1) != expectedCipherHex) return false;
            if (HexOf(tag1) != expectedTagHex) return false;

            // 2) AAD 敏感性：加 20 字节 AAD 后密文不变、标签必须改变
            byte[] cipher2 = new byte[16];
            byte[] tag2 = new byte[TagLength];
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.Aes256Gcm, zeroKey128))
            {
                cipher.Encrypt(zeroNonce, new byte[20], plain, 16, cipher2, tag2);
            }
            if (HexOf(cipher2) != expectedCipherHex) return false;
            if (HexOf(tag2) == expectedTagHex) return false;

            // 2b) 用空 AAD 校验带 AAD 的标签必须被拒绝
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.Aes256Gcm, zeroKey128))
            {
                byte[] back = new byte[16];
                if (cipher.TryDecrypt(zeroNonce, new byte[0], cipher2, 16, back, tag2, out producedGuard)) return false;
            }

            // 2c) 参考（软件）GCM 也必须复现规范向量，防止自研实现漂移
            byte[] referenceTag;
            byte[] referenceCipher = SoftwareGcm(zeroKey128, zeroNonce, new byte[0], plain, out referenceTag);
            if (HexOf(referenceCipher) != expectedCipherHex) return false;
            if (HexOf(referenceTag) != expectedTagHex) return false;

            // 3) CNG 与独立软件实现交叉验证：256 位密钥 + 非零 nonce + 非零 AAD + 非整块长度
            byte[] key = Hex("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4");
            byte[] nonce = Hex("cafebabefacedbaddecaf888");
            byte[] aad = Encoding.ASCII.GetBytes("sealbox-gcm-cross-check");
            byte[] message = new byte[137];
            for (int i = 0; i < message.Length; i++) message[i] = (byte)(i * 7 + 3);

            byte[] cngCipher = new byte[message.Length];
            byte[] cngTag = new byte[TagLength];
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.Aes256Gcm, key))
            {
                cipher.Encrypt(nonce, aad, message, message.Length, cngCipher, cngTag);
            }

            byte[] softwareTag;
            byte[] softwareCipher = SoftwareGcm(key, nonce, aad, message, out softwareTag);
            if (!CryptographicOperations.FixedTimeEquals(cngCipher, softwareCipher)) return false;
            if (!CryptographicOperations.FixedTimeEquals(cngTag, softwareTag)) return false;

            // 3b) 正确标签可解、篡改标签被拒
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.Aes256Gcm, key))
            {
                byte[] back = new byte[message.Length];
                if (!cipher.TryDecrypt(nonce, aad, softwareCipher, softwareCipher.Length, back, softwareTag, out producedGuard)) return false;
                if (producedGuard != message.Length) return false;
                if (!CryptographicOperations.FixedTimeEquals(back, message)) return false;
            }

            byte[] tamperedTag = (byte[])softwareTag.Clone();
            tamperedTag[0] ^= 0x01;
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.Aes256Gcm, key))
            {
                byte[] back = new byte[message.Length];
                if (cipher.TryDecrypt(nonce, aad, softwareCipher, softwareCipher.Length, back, tamperedTag, out producedGuard)) return false;
            }

            return true;
        }

        // ---------------------------------------------------------------- ChaCha20-Poly1305 自检

        /// <summary>RFC 8439 §2.8.2：ChaCha20-Poly1305 AEAD（含 AAD）。</summary>
        private static bool SelfTestChaCha()
        {
            byte[] key = Hex("808182838485868788898a8b8c8d8e8f"
                          + "909192939495969798999a9b9c9d9e9f");
            byte[] nonce = Hex("070000004041424344454647");
            byte[] aad = Hex("50515253c0c1c2c3c4c5c6c7");
            byte[] plain = Encoding.ASCII.GetBytes(
                "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it.");
            const string expectedCipherHex =
                "d31a8d34648e60db7b86afbc53ef7ec2a4aded51296e08fea9e2b5a736ee62d6" +
                "3dbea45e8ca9671282fafb69da92728b1a71de0a9e060b2905d6a5b67ecd3b36" +
                "92ddbd7f2d778b8c9803aee328091b58fab324e4fad675945585808b4831d7bc" +
                "3ff4def08e4b7a9de576d26586cec64b6116";
            byte[] expectedTag = Hex("1ae10b594f09e26a7e902ecbd0600691");

            byte[] output = new byte[plain.Length];
            byte[] tag = new byte[TagLength];
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.ChaCha20Poly1305, key))
            {
                cipher.Encrypt(nonce, aad, plain, plain.Length, output, tag);
            }

            if (HexOf(output) != expectedCipherHex) return false;
            if (!CryptographicOperations.FixedTimeEquals(tag, expectedTag)) return false;

            int produced;
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.ChaCha20Poly1305, key))
            {
                byte[] back = new byte[plain.Length];
                if (!cipher.TryDecrypt(nonce, aad, output, output.Length, back, tag, out produced)) return false;
                if (!CryptographicOperations.FixedTimeEquals(back, plain)) return false;
            }

            byte[] badAad = (byte[])aad.Clone();
            badAad[0] ^= 0x01;
            using (CngAeadCipher cipher = CngAeadCipher.CreateForSelfTest(CipherSuite.ChaCha20Poly1305, key))
            {
                byte[] back = new byte[plain.Length];
                if (cipher.TryDecrypt(nonce, badAad, output, output.Length, back, tag, out produced)) return false;
            }

            return true;
        }

        // ---------------------------------------------------------------- 独立软件 GCM（仅交叉验证）

        /// <summary>软件 AES-GCM（GHASH + CTR），只用于交叉验证 CNG 实现。</summary>
        internal static byte[] SoftwareGcm(byte[] key, byte[] nonce, byte[] aad, byte[] plain, out byte[] tag)
        {
            byte[] h = AesBlock(key, new byte[16]);

            byte[] j0 = new byte[16];
            Buffer.BlockCopy(nonce, 0, j0, 0, 12);
            j0[15] = 1;

            byte[] cipher = new byte[plain.Length];
            byte[] counter = (byte[])j0.Clone();
            for (int offset = 0; offset < plain.Length; offset += 16)
            {
                IncrementCounter(counter);
                byte[] stream = AesBlock(key, counter);
                int count = Math.Min(16, plain.Length - offset);
                for (int i = 0; i < count; i++) cipher[offset + i] = (byte)(plain[offset + i] ^ stream[i]);
            }

            byte[] accumulator = new byte[16];
            GhashUpdate(accumulator, h, aad);
            GhashUpdate(accumulator, h, cipher);
            byte[] lengths = new byte[16];
            PutBitLength(lengths, 0, (long)aad.Length * 8);
            PutBitLength(lengths, 8, (long)cipher.Length * 8);
            Xor(accumulator, lengths);
            MultiplyGf(accumulator, h);

            tag = AesBlock(key, j0);
            Xor(tag, accumulator);
            return cipher;
        }

        private static void GhashUpdate(byte[] accumulator, byte[] h, byte[] data)
        {
            if (data == null || data.Length == 0) return;
            int offset = 0;
            byte[] block = new byte[16];
            while (offset < data.Length)
            {
                Array.Clear(block, 0, 16);
                int count = Math.Min(16, data.Length - offset);
                Buffer.BlockCopy(data, offset, block, 0, count);
                Xor(accumulator, block);
                MultiplyGf(accumulator, h);
                offset += count;
            }
        }

        private static void IncrementCounter(byte[] counter)
        {
            for (int i = 15; i >= 12; i--)
            {
                if (++counter[i] != 0) break;
            }
        }

        private static void PutBitLength(byte[] buffer, int offset, long bits)
        {
            for (int i = 0; i < 8; i++) buffer[offset + i] = (byte)((bits >> (8 * (7 - i))) & 0xFF);
        }

        private static void Xor(byte[] target, byte[] other)
        {
            for (int i = 0; i < target.Length; i++) target[i] ^= other[i];
        }

        /// <summary>GF(2^128) 乘法（GCM 位序，MSB-first），结果写回 x。</summary>
        private static void MultiplyGf(byte[] x, byte[] y)
        {
            byte[] z = new byte[16];
            byte[] v = (byte[])y.Clone();
            for (int i = 0; i < 128; i++)
            {
                if ((x[i >> 3] & (1 << (7 - (i & 7)))) != 0) Xor(z, v);

                bool lowBit = (v[15] & 1) != 0;
                for (int j = 15; j > 0; j--) v[j] = (byte)((v[j] >> 1) | ((v[j - 1] & 1) << 7));
                v[0] = (byte)(v[0] >> 1);
                if (lowBit) v[0] ^= 0xE1;
            }
            Buffer.BlockCopy(z, 0, x, 0, 16);
        }

        private static byte[] AesBlock(byte[] key, byte[] block)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = key;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.None;
                using (ICryptoTransform encryptor = aes.CreateEncryptor())
                {
                    return encryptor.TransformFinalBlock(block, 0, block.Length);
                }
            }
        }

        private static string HexOf(byte[] data)
        {
            return BitConverter.ToString(data).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static byte[] Hex(string text)
        {
            byte[] data = new byte[text.Length / 2];
            for (int i = 0; i < data.Length; i++) data[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);
            return data;
        }

        internal static string AlgorithmId(CipherSuite suite)
        {
            return suite == CipherSuite.ChaCha20Poly1305 ? ChaChaAlgorithm : AesAlgorithm;
        }

        internal static byte[] ChainingModeValue()
        {
            // BCryptSetProperty 需要宽字符数据（含结尾 NUL，与 sizeof(L"...") 一致）
            return Encoding.Unicode.GetBytes(AesGcmChainingMode + "\0");
        }

        // ---------------------------------------------------------------- P/Invoke

        [StructLayout(LayoutKind.Sequential)]
        internal struct AuthModeInfo
        {
            public int cbSize;
            public int dwInfoVersion;
            public IntPtr pbNonce;
            public int cbNonce;
            public IntPtr pbAuthData;
            public int cbAuthData;
            public IntPtr pbTag;
            public int cbTag;
            public IntPtr pbMacContext;
            public int cbMacContext;
            public int cbAAD;
            public long cbData;
            public int dwFlags;
        }

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        internal static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string algorithmId,
                                                               string implementation, int flags);

        [DllImport("bcrypt.dll")]
        internal static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm, int flags);

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        internal static extern int BCryptSetProperty(IntPtr obj, string property, byte[] value, int valueLength, int flags);

        [DllImport("bcrypt.dll")]
        internal static extern int BCryptGenerateSymmetricKey(IntPtr algorithm, out IntPtr key, IntPtr keyObject,
                                                              int keyObjectLength, byte[] secret, int secretLength,
                                                              int flags);

        [DllImport("bcrypt.dll")]
        internal static extern int BCryptDestroyKey(IntPtr key);

        [DllImport("bcrypt.dll")]
        internal static extern int BCryptEncrypt(IntPtr key, byte[] input, int inputLength, IntPtr paddingInfo,
                                                 byte[] iv, int ivLength, byte[] output, int outputLength,
                                                 out int result, int flags);

        [DllImport("bcrypt.dll")]
        internal static extern int BCryptDecrypt(IntPtr key, byte[] input, int inputLength, IntPtr paddingInfo,
                                                 byte[] iv, int ivLength, byte[] output, int outputLength,
                                                 out int result, int flags);
    }

    /// <summary>一个 AEAD 会话（每份密文一个密钥句柄），IDisposable 释放 CNG 句柄。</summary>
    internal sealed class CngAeadCipher : IDisposable
    {
        private IntPtr _algorithm = IntPtr.Zero;
        private IntPtr _key = IntPtr.Zero;
        private bool _nonceViaIv;
        private bool _retried;

        private CngAeadCipher() { }

        public static CngAeadCipher Create(CipherSuite suite, byte[] key)
        {
            if (suite != CipherSuite.Aes256Gcm && suite != CipherSuite.ChaCha20Poly1305)
                throw new SealBoxException("不支持的加密方案。");
            if (key == null || key.Length != 32)
                throw new SealBoxException("AEAD 需要 256 位密钥。");
            return CreateInternal(suite, key);
        }

        /// <summary>仅供自检：允许非 256 位密钥，用来复现标准测试向量。</summary>
        internal static CngAeadCipher CreateForSelfTest(CipherSuite suite, byte[] key)
        {
            return CreateInternal(suite, key);
        }

        private static CngAeadCipher CreateInternal(CipherSuite suite, byte[] key)
        {
            var cipher = new CngAeadCipher();
            try
            {
                int status = CngAead.BCryptOpenAlgorithmProvider(out cipher._algorithm,
                                                                CngAead.AlgorithmId(suite), null, 0);
                if (status != 0) throw new SealBoxException("当前系统不支持该加密方案（CNG 打开失败：" + status + "）。");

                if (suite == CipherSuite.Aes256Gcm)
                {
                    byte[] mode = CngAead.ChainingModeValue();
                    status = CngAead.BCryptSetProperty(cipher._algorithm, "ChainingMode", mode, mode.Length, 0);
                    if (status != 0) throw new SealBoxException("无法为该算法设置 GCM 模式（" + status + "）。");
                }

                status = CngAead.BCryptGenerateSymmetricKey(cipher._algorithm, out cipher._key, IntPtr.Zero, 0,
                                                            key, key.Length, 0);
                if (status != 0)
                {
                    cipher._key = IntPtr.Zero;
                    throw new SealBoxException("无法导入密钥（CNG 错误：" + status + "）。");
                }
                return cipher;
            }
            catch
            {
                cipher.Dispose();
                throw;
            }
        }

        public void Encrypt(byte[] nonce, byte[] aad, byte[] plain, int plainLength, byte[] output, byte[] tag)
        {
            int produced;
            Run(true, nonce, aad, plain, plainLength, output, tag, out produced);
        }

        public bool TryDecrypt(byte[] nonce, byte[] aad, byte[] cipherText, int cipherLength,
                              byte[] plain, byte[] tag, out int plainLength)
        {
            return Run(false, nonce, aad, cipherText, cipherLength, plain, tag, out plainLength);
        }

        private bool Run(bool encrypt, byte[] nonce, byte[] aad, byte[] input, int inputLength,
                         byte[] output, byte[] tag, out int produced)
        {
            produced = 0;
            if (nonce == null || nonce.Length != CngAead.NonceLength) throw new SealBoxException("nonce 长度不正确。");
            if (tag == null || tag.Length != CngAead.TagLength) throw new SealBoxException("标签长度不正确。");

            byte[] authData = aad == null ? new byte[0] : aad;
            GCHandle handleNonce = GCHandle.Alloc(nonce, GCHandleType.Pinned);
            GCHandle handleAad = GCHandle.Alloc(authData, GCHandleType.Pinned);
            GCHandle handleTag = GCHandle.Alloc(tag, GCHandleType.Pinned);
            IntPtr infoPointer = IntPtr.Zero;
            try
            {
                var info = new CngAead.AuthModeInfo();
                info.cbSize = Marshal.SizeOf(typeof(CngAead.AuthModeInfo));
                info.dwInfoVersion = 1;
                if (!_nonceViaIv)
                {
                    info.pbNonce = handleNonce.AddrOfPinnedObject();
                    info.cbNonce = nonce.Length;
                }
                info.pbAuthData = handleAad.AddrOfPinnedObject();
                info.cbAuthData = authData.Length;
                info.pbTag = handleTag.AddrOfPinnedObject();
                info.cbTag = tag.Length;

                infoPointer = Marshal.AllocHGlobal(info.cbSize);
                Marshal.StructureToPtr(info, infoPointer, false);

                byte[] iv = _nonceViaIv ? nonce : null;
                int ivLength = _nonceViaIv ? nonce.Length : 0;
                int result;

                int status = encrypt
                    ? CngAead.BCryptEncrypt(_key, input, inputLength, infoPointer, iv, ivLength,
                                            output, output.Length, out result, 0)
                    : CngAead.BCryptDecrypt(_key, input, inputLength, infoPointer, iv, ivLength,
                                            output, output.Length, out result, 0);

                if (status != 0)
                {
                    // 不同 Windows 版本对 AEAD nonce 的传入位置略有差异：首次失败时改用 pbIV 再试一次
                    if (encrypt && !_nonceViaIv && !_retried)
                    {
                        _retried = true;
                        _nonceViaIv = true;
                        bool retryOk = false;
                        try { retryOk = Run(true, nonce, aad, input, inputLength, output, tag, out produced); }
                        catch { retryOk = false; }
                        if (retryOk) return true;
                    }

                    // STATUS_AUTH_TAG_MISMATCH = 0xC000A002：认证失败
                    if (!encrypt) return false;
                    throw new SealBoxException("AEAD 加密失败（CNG 错误：" + status.ToString("X8") + "）。");
                }

                produced = result;
                return true;
            }
            finally
            {
                if (infoPointer != IntPtr.Zero) Marshal.FreeHGlobal(infoPointer);
                handleTag.Free();
                handleAad.Free();
                handleNonce.Free();
            }
        }

        public void Dispose()
        {
            if (_key != IntPtr.Zero)
            {
                try { CngAead.BCryptDestroyKey(_key); } catch { }
                _key = IntPtr.Zero;
            }
            if (_algorithm != IntPtr.Zero)
            {
                try { CngAead.BCryptCloseAlgorithmProvider(_algorithm, 0); } catch { }
                _algorithm = IntPtr.Zero;
            }
        }
    }
}
