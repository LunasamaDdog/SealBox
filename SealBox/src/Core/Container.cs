using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SealBox.Core
{
    public enum SizeMasking
    {
        None = 0,
        MiB1 = 1,
        MiB4 = 2,
        MiB16 = 3,
        Pow2 = 4
    }

    public enum TimestampDisguise
    {
        Now = 0,
        Fixed = 1,
        Random = 2
    }

    public delegate void ProgressHandler(long done, long total);

    public sealed class SealBoxException : Exception
    {
        public SealBoxException(string message) : base(message) { }
        public SealBoxException(string message, Exception inner) : base(message, inner) { }
    }

    public sealed class EncryptOptions
    {
        public string Password;
        public byte[] KeyFileMaster;
        public int Iterations = Crypto.DefaultIterations;
        public int ChunkSize = Container.DefaultChunkSize;
        public SizeMasking Masking = SizeMasking.MiB1;
        public TimestampDisguise Disguise = TimestampDisguise.Now;
        public string StoredName;
        public bool StoreTimestamp = true;
        /// <summary>
        /// 加密方案。AesCbcHmac 写 v5 容器（旧版程序仍能打开），
        /// Aes256Gcm / ChaCha20Poly1305 写 v6 容器（需要本版本或更新的程序）。
        /// </summary>
        public CipherSuite Suite = CipherSuite.Aes256Gcm;

        public KdfMode Mode
        {
            get
            {
                bool hasPassword = !string.IsNullOrEmpty(Password);
                bool hasKey = KeyFileMaster != null && KeyFileMaster.Length == Crypto.MasterLength;
                if (hasPassword && hasKey) return KdfMode.PasswordAndKeyFile;
                if (hasKey) return KdfMode.KeyFile;
                if (hasPassword) return KdfMode.Password;
                throw new SealBoxException("请填写密码，或选择一个密钥文件。");
            }
        }

        public byte[] PasswordBytes
        {
            get { return string.IsNullOrEmpty(Password) ? null : Encoding.UTF8.GetBytes(Password); }
        }
    }

    public sealed class DecryptOptions
    {
        public string Password;
        public byte[] KeyFileMaster;
        public bool AllowPartialRecovery = false;   // 安全优先：默认严格，损坏即失败，不落任何已解密数据
        public bool RestoreTimestamp = true;

        public DecryptOptions() { }

        public DecryptOptions(string password, byte[] keyFileMaster)
        {
            Password = password;
            KeyFileMaster = keyFileMaster;
        }
    }

    public sealed class DecryptResult
    {
        public string OutputPath;
        public string OriginalName;
        public long Size;
        public bool Partial;
        public string Warning;
    }

    public sealed class ContainerInfo
    {
        public int Version;
        public KdfMode Mode;
        public CipherSuite Suite = CipherSuite.AesCbcHmac;
        public int ChunkSize;
        public bool Padded;
        public bool HasTimestamp;
        public int Iterations;
        public long ChunkCount;
        public long FileSize;
        public bool Valid;
        public string Problem;
    }

    /// <summary>
    /// 容器格式。
    ///
    /// 头部 48 字节（无任何明文常量，参数块被掩码）：
    ///   0 salt[16] | 16 iv[16] | 32 掩码后的参数块[16]
    ///   参数块 = version | kdfMode | flags(bit0=带填充) | suite | iterations(UInt32) | chunkSize(UInt32) | chunkCount(UInt32)
    ///   参数块与 HKDF(salt‖iv, salt, "SealBox/v5/hdr", 16) 异或，因此版本、方案、迭代次数、分块大小
    ///   都不会以明文出现在密文里，整份文件与随机数据无法区分。参数块本身受逐块完整性保护。
    ///
    /// 数据体（每块 = 密文[clen] + 标签[tagLen]）：
    ///
    ///   方案 1（经典，写 v5，旧版程序可读）—— AES-256-CBC + HMAC-SHA256：
    ///     tagLen = 32；tag = HMAC(macKey, 头部 ‖ index(Int64) ‖ isLast(byte) ‖ 密文)
    ///     非末块 clen = chunkSize + 16（PKCS#7），末块 clen ≤ chunkSize + 16 且为 16 的整数倍
    ///     分块间 CBC 链接：第 i 块 IV = 第 i-1 块密文最后 16 字节；先验签再解密
    ///
    ///   方案 2 / 3（现代 AEAD，写 v6）—— AES-256-GCM / ChaCha20-Poly1305：
    ///     tagLen = 16；密文长度 = 明文长度（无填充）
    ///     nonce = 头部 IV 前 4 字节 ‖ index(Int64 大端)
    ///     AAD   = 头部(48) ‖ index(Int64 大端) ‖ isLast(byte)，与经典方案语义一致
    ///     每块独立认证；标签不符时不产生任何可信明文
    ///
    /// 明文内部（24 字节字段头 + 名字 + 随机填充 + 数据）：
    ///   0 plainVersion=2 | 1 flags(bit0=带修改时间) | 2 nameLen(UInt16)
    ///   4 origSize(Int64) | 12 padLen(UInt32) | 16 lastWriteTicks(Int64, UTC)
    ///
    /// 旧格式 v2（LegacyV2）、v3 / v4（LegacyV3 写入）与 v5 全部仍可解密。
    /// </summary>
    public static class Container
    {
        public const int FormatVersion = 6;          // 新加密（AEAD 方案）写 v6
        public const int ClassicFormatVersion = 5;   // 经典方案 AesCbcHmac 仍写 v5，旧版程序可读
        public const int PreviousFormatVersion = 5;  // v3 / v4 / v5 仍可解密
        public const byte PlainVersion = 2;
        public const int HeaderLength = 48;
        public const int TagLength = 32;             // 经典方案 HMAC-SHA256
        public const int AeadTagLength = CngAead.TagLength;  // AEAD 标签 16 字节
        public const int NoncePrefixLength = 4;      // AEAD nonce = 4 字节前缀 + 8 字节分块序号
        public const int DefaultChunkSize = 256 * 1024;
        public const int MinChunkSize = 16 * 1024;
        public const int MaxChunkSize = 8 * 1024 * 1024;
        private const int PreludeHeaderLength = 24;
        private const int ParamsOffset = 32;
        private const int ParamsLength = 16;

        /// <summary>某个方案是否可用（AEAD 依赖系统 CNG 支持）。</summary>
        public static bool IsSuiteAvailable(CipherSuite suite)
        {
            return CngAead.IsAvailable(suite);
        }

        /// <summary>当前系统上可用的最强 AEAD 方案；都不支持时退回经典方案。</summary>
        public static CipherSuite StrongestAvailableSuite()
        {
            if (CngAead.IsAvailable(CipherSuite.ChaCha20Poly1305)) return CipherSuite.ChaCha20Poly1305;
            if (CngAead.IsAvailable(CipherSuite.Aes256Gcm)) return CipherSuite.Aes256Gcm;
            return CipherSuite.AesCbcHmac;
        }

        /// <summary>用户可见的方案名（用于信息显示）。</summary>
        public static string SuiteDisplayName(CipherSuite suite)
        {
            switch (suite)
            {
                case CipherSuite.Aes256Gcm: return "AES-256-GCM";
                case CipherSuite.ChaCha20Poly1305: return "ChaCha20-Poly1305";
                default: return "AES-256-CBC + HMAC-SHA256";
            }
        }

        private static CipherSuite NormalizeSuite(CipherSuite suite)
        {
            if (suite != CipherSuite.Aes256Gcm && suite != CipherSuite.ChaCha20Poly1305)
                return CipherSuite.AesCbcHmac;
            if (!CngAead.IsAvailable(suite))
                throw new SealBoxException("当前系统不支持 " + SuiteDisplayName(suite)
                                           + "，请改用其他加密方案。");
            return suite;
        }

        // ---------------------------------------------------------------- 加密

        public static void EncryptFile(string sourcePath, string destPath, EncryptOptions options,
                                       ProgressHandler progress, CancellationToken token)
        {
            if (options == null) throw new ArgumentNullException("options");
            if (!File.Exists(sourcePath)) throw new SealBoxException("找不到文件：" + sourcePath);

            KdfMode mode = options.Mode;
            CipherSuite suite = NormalizeSuite(options.Suite);
            int formatVersion = suite == CipherSuite.AesCbcHmac ? ClassicFormatVersion : FormatVersion;
            byte[] passwordBytes = options.PasswordBytes;
            byte[] master = options.KeyFileMaster;
            int iterations = mode == KdfMode.KeyFile ? 0 : Crypto.ClampIterations(options.Iterations);
            int chunkSize = NormalizeChunkSize(options.ChunkSize);

            FileInfo sourceInfo = new FileInfo(sourcePath);
            long originalSize = sourceInfo.Length;
            string storedName = NameUtil.SanitizeStoredName(
                string.IsNullOrEmpty(options.StoredName) ? sourceInfo.Name : options.StoredName);
            byte[] nameBytes = Encoding.UTF8.GetBytes(storedName);
            if (nameBytes.Length > 240) nameBytes = Encoding.UTF8.GetBytes(NameUtil.Truncate(storedName, 64));

            long ticks = options.StoreTimestamp ? sourceInfo.LastWriteTimeUtc.Ticks : 0;

            long preludeLength = PreludeHeaderLength + nameBytes.Length;
            long contentLength = preludeLength + originalSize;
            long padLength = ComputePadLength(options.Masking, contentLength);
            long totalPlain = contentLength + padLength;

            byte[] salt = Crypto.RandomBytes(Crypto.SaltLength);
            byte[] iv = Crypto.RandomBytes(Crypto.IvLength);

            byte[] header = new byte[HeaderLength];
            Buffer.BlockCopy(salt, 0, header, 0, 16);
            Buffer.BlockCopy(iv, 0, header, 16, 16);
            // 参数块与盐/IV 派生的掩码异或：整个 48 字节头部都不含任何明文常量
            WriteParameters(header, salt, iv, (byte)formatVersion, mode, padLength > 0, iterations,
                            chunkSize, (uint)((totalPlain + chunkSize - 1) / chunkSize), suite);

            byte[] prelude = new byte[preludeLength];
            prelude[0] = PlainVersion;
            prelude[1] = (byte)(ticks > 0 ? 1 : 0);
            prelude[2] = (byte)(nameBytes.Length & 0xFF);
            prelude[3] = (byte)((nameBytes.Length >> 8) & 0xFF);
            BinUtil.PutInt64(prelude, 4, originalSize);
            BinUtil.PutUInt32(prelude, 12, (uint)padLength);
            BinUtil.PutInt64(prelude, 16, ticks);
            Buffer.BlockCopy(nameBytes, 0, prelude, PreludeHeaderLength, nameBytes.Length);

            byte[] encKey = null;
            byte[] macKey = null;
            Crypto.DeriveKeysV4(mode, passwordBytes, master, salt, iterations, out encKey, out macKey);

            string tempPath = destPath + ".part-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            bool completed = false;
            // 明文缓冲区在 try 之外声明，保证异常中断时也能在 finally 里清零
            byte[] plainBuffer = null;
            try
            {
                using (var source = new FileStream(BinUtil.LongPath(sourcePath), FileMode.Open, FileAccess.Read,
                                                   FileShare.Read, 1024 * 1024, FileOptions.SequentialScan))
                using (var output = new FileStream(BinUtil.LongPath(tempPath), FileMode.Create, FileAccess.Write,
                                                   FileShare.None, 1024 * 1024, FileOptions.SequentialScan))
                using (var aes = Aes.Create())
                using (CngAeadCipher aead = suite == CipherSuite.AesCbcHmac ? null : CngAeadCipher.Create(suite, encKey))
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                {
                    output.Write(header, 0, header.Length);

                    aes.Key = encKey;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.None;

                    plainBuffer = new byte[chunkSize + 16];
                    byte[] cipherBuffer = new byte[chunkSize + 16];
                    byte[] previousCipher = null;
                    long plainPosition = 0;
                    long chunkIndex = 0;

                    while (plainPosition < totalPlain)
                    {
                        token.ThrowIfCancellationRequested();

                        int want = (int)Math.Min(chunkSize, totalPlain - plainPosition);
                        FillChunk(plainBuffer, want, plainPosition, prelude, padLength, source, rng);

                        bool isLast = plainPosition + want >= totalPlain;
                        int cipherLength;

                        if (aead == null)
                        {
                            byte[] chunkIv = chunkIndex == 0 ? iv : previousCipher;
                            // PKCS#7：每块都补齐（末块 1..16 字节，整块则多补一整块）
                            cipherLength = ((want / 16) + 1) * 16;
                            byte paddingValue = (byte)(cipherLength - want);
                            for (int k = want; k < cipherLength; k++) plainBuffer[k] = paddingValue;

                            aes.IV = chunkIv;
                            int produced;
                            using (ICryptoTransform encryptor = aes.CreateEncryptor())
                            {
                                produced = encryptor.TransformBlock(plainBuffer, 0, cipherLength, cipherBuffer, 0);
                            }
                            if (produced != cipherLength) throw new SealBoxException("加密失败（分块长度异常）。");

                            byte[] tag = ComputeChunkTag(macKey, header, chunkIndex, isLast, cipherBuffer, cipherLength);
                            output.Write(cipherBuffer, 0, cipherLength);
                            output.Write(tag, 0, tag.Length);

                            previousCipher = new byte[16];
                            Buffer.BlockCopy(cipherBuffer, cipherLength - 16, previousCipher, 0, 16);
                        }
                        else
                        {
                            // AEAD：密文长度等于明文长度，认证标签由算法自身产生
                            cipherLength = want;
                            byte[] nonce = BuildChunkNonce(iv, chunkIndex);
                            byte[] tag = new byte[AeadTagLength];
                            aead.Encrypt(nonce, BuildChunkAad(header, chunkIndex, isLast),
                                         plainBuffer, want, cipherBuffer, tag);
                            output.Write(cipherBuffer, 0, cipherLength);
                            output.Write(tag, 0, tag.Length);
                        }

                        plainPosition += want;
                        chunkIndex++;
                        if (progress != null) progress(plainPosition, totalPlain);
                    }

                    Array.Clear(plainBuffer, 0, plainBuffer.Length);
                    output.Flush(true);
                }

                if (File.Exists(destPath))
                {
                    File.SetAttributes(destPath, FileAttributes.Normal);
                    File.Delete(destPath);
                }
                File.Move(tempPath, destPath);
                ApplyDisguise(destPath, options.Disguise);
                completed = true;
                if (progress != null) progress(totalPlain, totalPlain);
            }
            finally
            {
                if (plainBuffer != null) Array.Clear(plainBuffer, 0, plainBuffer.Length);
                Crypto.Wipe(encKey);
                Crypto.Wipe(macKey);
                Crypto.Wipe(passwordBytes);
                if (!completed) BinUtil.SecureDelete(tempPath, token);
            }
        }

        // ---------------------------------------------------------------- 解密

        public static DecryptResult DecryptFile(string sourcePath, string outputDirectory, DecryptOptions options,
                                                ProgressHandler progress, CancellationToken token)
        {
            if (options == null) options = new DecryptOptions();
            ContainerInfo info = Probe(sourcePath);

            if (info.Version == 2)
            {
                return LegacyV2.DecryptFile(sourcePath, outputDirectory, options.Password, options.KeyFileMaster,
                                            options.AllowPartialRecovery, options.RestoreTimestamp, progress, token);
            }
            if (!info.Valid) throw new SealBoxException(info.Problem == null ? "不是本程序生成的加密文件。" : info.Problem);

            return DecryptChunked(sourcePath, outputDirectory, options, info, progress, token);
        }

        private static DecryptResult DecryptChunked(string sourcePath, string outputDirectory, DecryptOptions options,
                                                 ContainerInfo info, ProgressHandler progress, CancellationToken token)
        {
            KdfMode mode = info.Mode;
            CipherSuite suite = info.Suite;
            bool pkcs7 = info.Version >= 4 && suite == CipherSuite.AesCbcHmac;
            int tagLength = suite == CipherSuite.AesCbcHmac ? TagLength : AeadTagLength;
            CngAeadCipher aead = null;
            bool needsPassword = mode == KdfMode.Password || mode == KdfMode.PasswordAndKeyFile;
            bool needsKeyFile = mode == KdfMode.KeyFile || mode == KdfMode.PasswordAndKeyFile;
            byte[] passwordBytes = string.IsNullOrEmpty(options.Password) ? null : Encoding.UTF8.GetBytes(options.Password);

            if (needsPassword && (passwordBytes == null || passwordBytes.Length == 0))
                throw new SealBoxException("该文件需要密码。");
            if (needsKeyFile && (options.KeyFileMaster == null || options.KeyFileMaster.Length != Crypto.MasterLength))
                throw new SealBoxException("该文件需要密钥文件。");
            if (string.IsNullOrEmpty(outputDirectory))
                outputDirectory = Path.GetDirectoryName(Path.GetFullPath(sourcePath));

            long bodyLength = info.FileSize - HeaderLength;
            if (bodyLength <= 0) throw new SealBoxException("文件已损坏（没有数据体）。");

            byte[] header = new byte[HeaderLength];
            byte[] salt = new byte[Crypto.SaltLength];
            byte[] iv = new byte[Crypto.IvLength];
            byte[] encKey = null;
            byte[] macKey = null;
            string outputPath = null;
            string outputTempPath = null;
            FileStream output = null;
            bool completed = false;
            // 明文相关缓冲区在 try 之外声明，异常中断时也能在 finally 里清零
            byte[] plainBuffer = null;
            byte[] preludeBuffer = null;
            byte[] nameBuffer = null;

            try
            {
                using (var input = new FileStream(BinUtil.LongPath(sourcePath), FileMode.Open, FileAccess.Read,
                                                  FileShare.Read, 1024 * 1024, FileOptions.SequentialScan))
                using (var aes = Aes.Create())
                {
                    BinUtil.ReadExact(input, header, 0, HeaderLength);
                    Buffer.BlockCopy(header, 0, salt, 0, Crypto.SaltLength);
                    Buffer.BlockCopy(header, 16, iv, 0, Crypto.IvLength);

                    int chunkSize = NormalizeChunkSize(info.ChunkSize);
                    int headerIterations = mode == KdfMode.KeyFile ? 0 : info.Iterations;
                    if (mode != KdfMode.KeyFile &&
                        (headerIterations < Crypto.MinIterations || headerIterations > Crypto.MaxIterations))
                        throw new SealBoxException("文件头损坏（迭代次数异常）。");
                    if (info.Version >= 4)
                        Crypto.DeriveKeysV4(mode, passwordBytes, options.KeyFileMaster, salt, headerIterations,
                                            out encKey, out macKey);
                    else
                        Crypto.DeriveKeys(mode, passwordBytes, options.KeyFileMaster, salt, headerIterations,
                                          out encKey, out macKey);

                    aes.Key = encKey;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.None;
                    if (suite != CipherSuite.AesCbcHmac) aead = CngAeadCipher.Create(suite, encKey);

                    plainBuffer = new byte[chunkSize + 16];
                    byte[] cipherBuffer = new byte[chunkSize + 16];
                    byte[] tagBuffer = new byte[tagLength];
                    byte[] previousCipher = null;

                    bool preludeParsed = false;
                    int preludeFilled = 0;
                    preludeBuffer = new byte[PreludeHeaderLength];
                    nameBuffer = new byte[0];
                    int nameFilled = 0;
                    string originalName = "恢复的文件";
                    long padRemaining = 0;
                    long dataRemaining = 0;
                    long originalSize = 0;
                    long timestampTicks = 0;

                    long remaining = bodyLength;
                    long cipherDone = 0;
                    long chunkIndex = 0;
                    bool partial = false;
                    string warning = null;

                    long expectedChunks = info.ChunkCount;   // v5 的该字段在掩码参数块里
                    if (expectedChunks <= 0 || expectedChunks > (1L << 30))
                        throw new SealBoxException("文件头损坏（分块数量异常）。");

                    while (chunkIndex < expectedChunks)
                    {
                        token.ThrowIfCancellationRequested();

                        bool isLast = chunkIndex == expectedChunks - 1;
                        int cipherLength;

                        // 非末块密文长度：v4 带 PKCS#7 整块多 16 字节，v3 无填充
                        int fullChunkCipher = pkcs7 ? chunkSize + 16 : chunkSize;

                        if (isLast)
                        {
                            if (remaining < tagLength)
                                throw new SealBoxException("文件已被截断（数据不足）。");
                            long tail = remaining - tagLength;
                            if (tail > fullChunkCipher)
                                throw new SealBoxException("文件尾部有多余数据，可能被修改过。");
                            // 经典方案末块按 16 字节对齐；AEAD 密文长度等于明文长度，无需对齐
                            if (tail <= 0 || (pkcs7 && tail % 16 != 0))
                                throw new SealBoxException("文件已损坏（分块长度异常）。");
                            cipherLength = (int)tail;
                        }
                        else
                        {
                            if (remaining < fullChunkCipher + tagLength)
                                throw new SealBoxException("文件已被截断（数据不足）。");
                            cipherLength = fullChunkCipher;
                        }

                        BinUtil.ReadExact(input, cipherBuffer, 0, cipherLength);
                        BinUtil.ReadExact(input, tagBuffer, 0, tagLength);

                        int plainLength = 0;
                        bool tagOk;

                        if (aead != null)
                        {
                            // AEAD 自己校验标签；标签不符时不产生任何可信明文
                            tagOk = aead.TryDecrypt(BuildChunkNonce(iv, chunkIndex), BuildChunkAad(header, chunkIndex, isLast),
                                                    cipherBuffer, cipherLength, plainBuffer, tagBuffer, out plainLength);
                        }
                        else
                        {
                            byte[] expected = ComputeChunkTag(macKey, header, chunkIndex, isLast, cipherBuffer, cipherLength);
                            tagOk = CryptographicOperations.FixedTimeEquals(expected, tagBuffer);
                            if (tagOk)
                            {
                                aes.IV = chunkIndex == 0 ? iv : previousCipher;
                                using (ICryptoTransform decryptor = aes.CreateDecryptor())
                                {
                                    plainLength = decryptor.TransformBlock(cipherBuffer, 0, cipherLength, plainBuffer, 0);
                                }
                                if (plainLength != cipherLength) throw new SealBoxException("解密失败（分块长度异常）。");
                            }
                        }

                        if (!tagOk)
                        {
                            warning = DescribeTagFailure(chunkIndex, isLast, dataRemaining, partial, options, chunkSize);
                            partial = true;
                            break;
                        }

                        if (aead == null && cipherLength >= 16)
                        {
                            previousCipher = new byte[16];
                            Buffer.BlockCopy(cipherBuffer, cipherLength - 16, previousCipher, 0, 16);
                        }

                        if (pkcs7)
                        {
                            // PKCS#7 校验：末字节为填充长度，且所有填充字节必须相等
                            int padCount = plainBuffer[plainLength - 1];
                            if (padCount < 1 || padCount > 16 || padCount > plainLength)
                                throw new SealBoxException("文件已损坏（填充无效）。");
                            for (int padIndex = plainLength - padCount; padIndex < plainLength; padIndex++)
                            {
                                if (plainBuffer[padIndex] != (byte)padCount)
                                    throw new SealBoxException("文件已损坏（填充无效）。");
                            }
                            plainLength -= padCount;
                        }

                        int offset = 0;
                        while (offset < plainLength)
                        {
                            if (!preludeParsed)
                            {
                                int need = PreludeHeaderLength - preludeFilled;
                                int take = Math.Min(need, plainLength - offset);
                                Buffer.BlockCopy(plainBuffer, offset, preludeBuffer, preludeFilled, take);
                                preludeFilled += take;
                                offset += take;

                                if (preludeFilled == PreludeHeaderLength)
                                {
                                    int nameLength = 0;
                                    ParsePrelude(preludeBuffer, ref originalSize, ref padRemaining,
                                                 ref timestampTicks, ref nameLength);
                                    if (nameLength < 0 || nameLength > 240) throw new SealBoxException("文件头异常。");
                                    if (originalSize < 0) throw new SealBoxException("文件头异常。");
                                    if (padRemaining < 0) throw new SealBoxException("文件头异常。");
                                    dataRemaining = originalSize;
                                    nameBuffer = new byte[nameLength];
                                    preludeParsed = true;
                                    if (nameLength == 0)
                                    {
                                        OpenOutput(outputDirectory, nameBuffer, ref originalName, ref outputPath, ref outputTempPath, ref output);
                                    }
                                }
                                continue;
                            }

                            if (nameFilled < nameBuffer.Length)
                            {
                                int need = nameBuffer.Length - nameFilled;
                                int take = Math.Min(need, plainLength - offset);
                                Buffer.BlockCopy(plainBuffer, offset, nameBuffer, nameFilled, take);
                                nameFilled += take;
                                offset += take;
                                if (nameFilled == nameBuffer.Length)
                                {
                                    OpenOutput(outputDirectory, nameBuffer, ref originalName, ref outputPath, ref outputTempPath, ref output);
                                }
                                continue;
                            }

                            if (padRemaining > 0)
                            {
                                int take = (int)Math.Min(padRemaining, plainLength - offset);
                                padRemaining -= take;
                                offset += take;
                                continue;
                            }

                            if (dataRemaining <= 0)
                            {
                                offset = plainLength;
                                continue;
                            }

                            int write = (int)Math.Min(dataRemaining, plainLength - offset);
                            if (output == null)
                            {
                                OpenOutput(outputDirectory, nameBuffer, ref originalName, ref outputPath, ref outputTempPath, ref output);
                            }
                            output.Write(plainBuffer, offset, write);
                            dataRemaining -= write;
                            offset += write;
                        }

                        cipherDone += cipherLength + tagLength;
                        remaining -= cipherLength + tagLength;
                        chunkIndex++;
                        if (progress != null) progress(cipherDone, bodyLength);
                    }

                    Array.Clear(plainBuffer, 0, plainBuffer.Length);

                    if (!preludeParsed)
                        throw new SealBoxException("文件已损坏（缺少文件头）。");

                    if (!partial && remaining != 0)
                        throw new SealBoxException("文件尾部有多余数据，可能被修改过。");

                    if (dataRemaining > 0)
                    {
                        if (!options.AllowPartialRecovery)
                            throw new SealBoxException("解密数据不完整，文件可能已损坏。");
                        partial = true;
                        if (warning == null)
                            warning = "文件不完整，只恢复了其中的 " + NameUtil.FormatSize(originalSize - dataRemaining) + "。";
                    }

                    if (output == null)
                    {
                        OpenOutput(outputDirectory, nameBuffer, ref originalName, ref outputPath, ref outputTempPath, ref output);
                    }

                    output.Flush(true);
                    long writtenSize = originalSize - dataRemaining;
                    output.Dispose();
                    output = null;

                    // 写到临时名字、成功后再改名：即使进程被强杀或断电，
                    // 磁盘上也只会留下一个 *.part-xxxx 残片（下次运行会自动清理），
                    // 不会留下一个名字看起来"正常"的半截明文文件。
                    if (File.Exists(outputPath)) outputPath = NameUtil.UniquePath(outputDirectory, originalName);
                    File.Move(outputTempPath, outputPath);
                    outputTempPath = null;

                    if (options.RestoreTimestamp && timestampTicks > 0)
                    {
                        try { File.SetLastWriteTimeUtc(outputPath, new DateTime(timestampTicks, DateTimeKind.Utc)); }
                        catch { }
                    }

                    completed = true;
                    return new DecryptResult
                    {
                        OutputPath = outputPath,
                        OriginalName = originalName,
                        Size = writtenSize,
                        Partial = partial,
                        Warning = warning
                    };
                }
            }
            catch (CryptographicException ex)
            {
                throw new SealBoxException("密码 / 密钥文件不正确，或文件已被修改、损坏。", ex);
            }
            finally
            {
                if (aead != null) { try { aead.Dispose(); } catch { } }
                if (output != null) { try { output.Dispose(); } catch { } }
                Crypto.Wipe(encKey);
                Crypto.Wipe(macKey);
                Crypto.Wipe(passwordBytes);
                if (plainBuffer != null) Array.Clear(plainBuffer, 0, plainBuffer.Length);
                if (preludeBuffer != null) Array.Clear(preludeBuffer, 0, preludeBuffer.Length);
                if (nameBuffer != null) Array.Clear(nameBuffer, 0, nameBuffer.Length);
                // 解密失败留下的半截明文：临时文件先覆写再删除，尽量不把明文留在磁盘上
                if (!completed)
                {
                    BinUtil.SecureDelete(outputTempPath, token);
                    if (outputTempPath == null) BinUtil.SecureDelete(outputPath, token);
                }
            }
        }

        /// <summary>
        /// 分块认证失败时的统一处理：
        /// 第 0 块失败一律视为密码 / 密钥文件错误或文件损坏（此时没有任何可信明文）；
        /// 其余块失败，只有在明确允许"保留可解密部分"时才继续，否则直接失败。
        /// </summary>
        private static string DescribeTagFailure(long chunkIndex, bool isLast, long dataRemaining, bool alreadyPartial,
                                                 DecryptOptions options, long chunkSize)
        {
            if (chunkIndex == 0)
                throw new SealBoxException("密码 / 密钥文件不正确，或文件已被修改、损坏。");
            if (isLast && dataRemaining <= 0 && !alreadyPartial)
                throw new SealBoxException("文件已损坏（最后一块校验失败）。");
            if (!options.AllowPartialRecovery)
                throw new SealBoxException("文件已损坏（第 " + chunkIndex.ToString() + " 块校验失败）。");

            return "密文在第 " + chunkIndex.ToString() + " 块（约 "
                   + NameUtil.FormatSize(chunkIndex * chunkSize)
                   + " 处）损坏，已保留前面完好的部分。";
        }

        /// <summary>
        /// 打开输出文件：真正写入的是 "最终文件名 + .part-xxxxxxxx" 临时文件，
        /// 解密全部成功后才改名成 finalName。这样被强杀/断电时磁盘上只留一个
        /// 明显的临时残片（下次运行自动清理），不会留下一个名字正常的半截明文。
        /// </summary>
        private static void OpenOutput(string outputDirectory, byte[] nameBytes,
                                       ref string originalName, ref string outputPath,
                                       ref string tempPath, ref FileStream output)
        {
            if (output != null) return;
            originalName = NameUtil.SanitizeStoredName(Encoding.UTF8.GetString(nameBytes));
            Directory.CreateDirectory(outputDirectory);
            outputPath = NameUtil.UniquePath(outputDirectory, originalName);
            tempPath = outputPath + ".part-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            output = new FileStream(BinUtil.LongPath(tempPath), FileMode.CreateNew, FileAccess.Write,
                                    FileShare.None, 1024 * 1024, FileOptions.SequentialScan);
        }

        // ---------------------------------------------------------------- 探测

        public static ContainerInfo Probe(string path)
        {
            var info = new ContainerInfo();
            try
            {
                using (var fs = new FileStream(BinUtil.LongPath(path), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    info.FileSize = fs.Length;
                    if (fs.Length < 88)
                    {
                        info.Problem = "文件太小，不是本程序生成的加密文件。";
                        return info;
                    }

                    byte[] header = new byte[HeaderLength];
                    BinUtil.ReadExact(fs, header, 0, HeaderLength);

                    // 先按 v5/v6 解参数块（无明文版本字节）；不成立再按旧版明文头识别
                    int paramsVersion;
                    KdfMode paramsMode;
                    bool paramsPadded;
                    int paramsIterations;
                    int paramsChunkSize;
                    uint paramsChunkCount;
                    CipherSuite paramsSuite;

                    if (TryReadParameters(header, out paramsVersion, out paramsMode, out paramsPadded,
                                          out paramsIterations, out paramsChunkSize, out paramsChunkCount,
                                          out paramsSuite))
                    {
                        long maskedBody = fs.Length - HeaderLength;
                        if (maskedBody <= 0) { info.Problem = "文件已损坏（没有数据体）。"; return info; }
                        info.Version = paramsVersion;
                        info.Mode = paramsMode;
                        info.Suite = paramsSuite;
                        info.Padded = paramsPadded;
                        info.ChunkSize = paramsChunkSize;
                        info.ChunkCount = paramsChunkCount;
                        info.Iterations = paramsIterations;
                        info.HasTimestamp = true;
                        info.Valid = true;
                        return info;
                    }

                    byte version = header[32];
                    byte modeValue = header[33];

                    if (version != 4 && version != 3 && version != 2)
                    {
                        info.Problem = "不是本程序生成的加密文件（或版本不受支持）。";
                        return info;
                    }

                    if (modeValue != (byte)KdfMode.Password && modeValue != (byte)KdfMode.KeyFile &&
                        modeValue != (byte)KdfMode.PasswordAndKeyFile)
                    {
                        info.Problem = "文件头损坏，无法识别密钥类型。";
                        return info;
                    }

                    info.Version = version;
                    info.Mode = (KdfMode)modeValue;
                    info.Padded = (header[34] & 1) != 0;

                    if (version >= 3)
                    {
                        info.ChunkSize = (int)BinUtil.GetUInt32(header, 40);
                        info.ChunkCount = BinUtil.GetUInt32(header, 44);
                        info.Iterations = info.Mode == KdfMode.KeyFile ? 0 : (int)BinUtil.GetUInt32(header, 36);
                        long body = fs.Length - HeaderLength;
                        if (body <= 0) { info.Problem = "文件已损坏（没有数据体）。"; return info; }
                    }
                    else
                    {
                        long ct = fs.Length - 40 - TagLength;
                        if (ct <= 0 || ct % 16 != 0) { info.Problem = "文件已损坏（长度异常）。"; return info; }
                    }

                    info.HasTimestamp = true;
                    info.Valid = true;
                    return info;
                }
            }
            catch (Exception ex)
            {
                info.Problem = "无法读取文件：" + ex.Message;
                return info;
            }
        }

        public static bool TryProbe(string path, out ContainerInfo info)
        {
            info = Probe(path);
            return info.Valid;
        }

        // ---------------------------------------------------------------- 内部

        private static int NormalizeChunkSize(int value)
        {
            if (value < MinChunkSize) return DefaultChunkSize;
            if (value > MaxChunkSize) value = MaxChunkSize;
            return (value / 16) * 16;
        }

        private static int ReadIterations(byte[] header, KdfMode mode)
        {
            if (mode == KdfMode.KeyFile) return 0;
            long value = BinUtil.GetUInt32(header, 36);
            if (value < Crypto.MinIterations || value > Crypto.MaxIterations)
                throw new SealBoxException("文件头损坏（迭代次数异常）。");
            return (int)value;
        }

        /// <summary>
        /// v5 参数块掩码：用盐与 IV 派生 16 字节掩码。
        /// 掩码来源是公开的（不依赖密码），目的不是保密，而是让"版本/派生方式/迭代次数/分块大小/分块数"
        /// 这些参数在密文中不可被指纹识别——整份文件因此与随机数据无法区分。
        /// 参数块仍被逐块 HMAC 覆盖，篡改必然被发现。
        /// </summary>
        private static byte[] HeaderMask(byte[] salt, byte[] iv)
        {
            byte[] ikm = new byte[32];
            Buffer.BlockCopy(salt, 0, ikm, 0, 16);
            Buffer.BlockCopy(iv, 0, ikm, 16, 16);
            byte[] mask = Crypto.Hkdf(ikm, salt, "SealBox/v5/hdr", ParamsLength);
            Array.Clear(ikm, 0, ikm.Length);
            return mask;
        }

        private static void WriteParameters(byte[] header, byte[] salt, byte[] iv, byte version, KdfMode mode,
                                           bool padded, int iterations, int chunkSize, uint chunkCount,
                                           CipherSuite suite)
        {
            byte[] parameters = new byte[ParamsLength];
            parameters[0] = version;
            parameters[1] = (byte)mode;
            parameters[2] = (byte)(padded ? 1 : 0);
            // v5 保留位固定为 0；v6 用它携带方案编号，旧格式参数块因此逐字节不变
            parameters[3] = version >= FormatVersion ? (byte)suite : (byte)0;
            BinUtil.PutUInt32(parameters, 4, (uint)iterations);
            BinUtil.PutUInt32(parameters, 8, (uint)chunkSize);
            BinUtil.PutUInt32(parameters, 12, chunkCount);

            byte[] mask = HeaderMask(salt, iv);
            for (int i = 0; i < ParamsLength; i++) header[ParamsOffset + i] = (byte)(parameters[i] ^ mask[i]);

            Array.Clear(parameters, 0, parameters.Length);
            Array.Clear(mask, 0, mask.Length);
        }

        /// <summary>尝试按 v5 / v6 解出参数块；只有全部字段自洽才认定，避免误判旧格式。</summary>
        private static bool TryReadParameters(byte[] header, out int version, out KdfMode mode, out bool padded,
                                             out int iterations, out int chunkSize, out uint chunkCount,
                                             out CipherSuite suite)
        {
            version = 0; mode = KdfMode.Password; padded = false;
            iterations = 0; chunkSize = 0; chunkCount = 0; suite = CipherSuite.AesCbcHmac;

            byte[] salt = new byte[16];
            byte[] iv = new byte[16];
            Buffer.BlockCopy(header, 0, salt, 0, 16);
            Buffer.BlockCopy(header, 16, iv, 0, 16);

            byte[] mask = HeaderMask(salt, iv);
            byte[] parameters = new byte[ParamsLength];
            for (int i = 0; i < ParamsLength; i++) parameters[i] = (byte)(header[ParamsOffset + i] ^ mask[i]);
            Array.Clear(mask, 0, mask.Length);

            int candidateVersion = parameters[0];
            byte candidateMode = parameters[1];
            int candidateFlags = parameters[2];
            int candidateReserved = parameters[3];
            long candidateIterations = BinUtil.GetUInt32(parameters, 4);
            long candidateChunkSize = BinUtil.GetUInt32(parameters, 8);
            long candidateChunkCount = BinUtil.GetUInt32(parameters, 12);
            Array.Clear(parameters, 0, parameters.Length);

            // v5：第 3 字节保留为 0，方案固定为经典 AES-CBC-HMAC
            // v6：第 3 字节携带方案编号（2 = AES-256-GCM，3 = ChaCha20-Poly1305）
            CipherSuite candidateSuite = CipherSuite.AesCbcHmac;
            bool suiteOk;
            if (candidateVersion == ClassicFormatVersion)
            {
                suiteOk = candidateReserved == 0;
            }
            else if (candidateVersion == FormatVersion)
            {
                candidateSuite = (CipherSuite)candidateReserved;
                suiteOk = candidateSuite == CipherSuite.Aes256Gcm || candidateSuite == CipherSuite.ChaCha20Poly1305;
            }
            else
            {
                suiteOk = false;
            }

            bool plausible = suiteOk
                             && (candidateMode == (byte)KdfMode.Password || candidateMode == (byte)KdfMode.KeyFile
                                 || candidateMode == (byte)KdfMode.PasswordAndKeyFile)
                             && (candidateFlags & ~1) == 0
                             && candidateChunkSize >= MinChunkSize && candidateChunkSize <= MaxChunkSize
                             && candidateChunkSize % 16 == 0
                             && candidateChunkCount >= 1 && candidateChunkCount <= (1L << 30);

            if (!plausible) return false;

            version = candidateVersion;
            mode = (KdfMode)candidateMode;
            padded = (candidateFlags & 1) != 0;
            iterations = (int)candidateIterations;
            chunkSize = (int)candidateChunkSize;
            chunkCount = (uint)candidateChunkCount;
            suite = candidateSuite;
            return true;
        }
        private static long ComputePadLength(SizeMasking masking, long contentLength)
        {
            long tier = 0;
            switch (masking)
            {
                case SizeMasking.MiB1: tier = 1024L * 1024; break;
                case SizeMasking.MiB4: tier = 4L * 1024 * 1024; break;
                case SizeMasking.MiB16: tier = 16L * 1024 * 1024; break;
                case SizeMasking.Pow2:
                    tier = 1;
                    while (tier < contentLength && tier < (1L << 40)) tier <<= 1;
                    break;
            }
            if (tier <= 0) return 0;
            long remainder = contentLength % tier;
            return remainder == 0 ? 0 : tier - remainder;
        }

        private static void ApplyDisguise(string path, TimestampDisguise disguise)
        {
            try
            {
                if (disguise == TimestampDisguise.Fixed)
                {
                    File.SetLastWriteTime(path, new DateTime(2020, 1, 1, 8, 0, 0));
                }
                else if (disguise == TimestampDisguise.Random)
                {
                    byte[] seed = Crypto.RandomBytes(8);
                    long span = (long)Math.Max(1, (DateTime.Now - new DateTime(2001, 1, 1)).TotalSeconds);
                    long offset = Math.Abs(BitConverter.ToInt64(seed, 0)) % span;
                    File.SetLastWriteTime(path, new DateTime(2001, 1, 1).AddSeconds(offset));
                }
            }
            catch { }
        }

        private static void FillChunk(byte[] buffer, int count, long plainPosition, byte[] prelude,
                                      long padLength, FileStream source, RandomNumberGenerator rng)
        {
            int filled = 0;
            long position = plainPosition;

            if (position < prelude.Length)
            {
                int take = (int)Math.Min(prelude.Length - position, count - filled);
                Buffer.BlockCopy(prelude, (int)position, buffer, filled, take);
                filled += take;
                position += take;
            }

            long padEnd = prelude.Length + padLength;
            if (filled < count && position < padEnd)
            {
                int take = (int)Math.Min(padEnd - position, count - filled);
                byte[] random = new byte[take];
                rng.GetBytes(random);
                Buffer.BlockCopy(random, 0, buffer, filled, take);
                filled += take;
                position += take;
            }

            while (filled < count)
            {
                int want = Math.Min(count - filled, 256 * 1024);
                int read = source.Read(buffer, filled, want);
                if (read <= 0) throw new SealBoxException("源文件在加密过程中被截断。");
                filled += read;
            }
        }

        internal static byte[] ComputeChunkTag(byte[] macKey, byte[] header, long index, bool isLast,
                                              byte[] cipher, int cipherLength)
        {
            using (var hmac = new HMACSHA256(macKey))
            {
                hmac.TransformBlock(header, 0, header.Length, null, 0);
                byte[] label = new byte[9];
                BinUtil.PutInt64(label, 0, index);
                label[8] = (byte)(isLast ? 1 : 0);
                hmac.TransformBlock(label, 0, label.Length, null, 0);
                hmac.TransformFinalBlock(cipher, 0, cipherLength);
                return hmac.Hash;
            }
        }

        /// <summary>
        /// AEAD 随机数：12 字节 = 4 字节文件级随机前缀（取自头部 IV 字段）+ 8 字节分块序号（大端）。
        /// 前缀每个文件都随机，序号在文件内唯一，因此同一密钥下不会出现重复 nonce。
        /// </summary>
        internal static byte[] BuildChunkNonce(byte[] headerIv, long chunkIndex)
        {
            byte[] nonce = new byte[CngAead.NonceLength];
            Buffer.BlockCopy(headerIv, 0, nonce, 0, NoncePrefixLength);
            for (int i = 0; i < 8; i++)
                nonce[NoncePrefixLength + i] = (byte)((chunkIndex >> (8 * (7 - i))) & 0xFF);
            return nonce;
        }

        /// <summary>
        /// AEAD 附加认证数据：48 字节头部 ‖ 分块序号(8) ‖ 是否末块(1)。
        /// 与经典方案的 HMAC 输入语义完全一致，因此头部与分块位置同样受完整性保护。
        /// </summary>
        internal static byte[] BuildChunkAad(byte[] header, long chunkIndex, bool isLast)
        {
            byte[] aad = new byte[HeaderLength + 9];
            Buffer.BlockCopy(header, 0, aad, 0, HeaderLength);
            for (int i = 0; i < 8; i++)
                aad[HeaderLength + i] = (byte)((chunkIndex >> (8 * (7 - i))) & 0xFF);
            aad[HeaderLength + 8] = (byte)(isLast ? 1 : 0);
            return aad;
        }

        private static void ParsePrelude(byte[] prelude, ref long originalSize, ref long padRemaining,
                                         ref long timestampTicks, ref int nameLength)
        {
            if (prelude[0] != PlainVersion) throw new SealBoxException("文件内部版本不受支持。");
            int flags = prelude[1];
            nameLength = prelude[2] | (prelude[3] << 8);
            originalSize = BinUtil.GetInt64(prelude, 4);
            padRemaining = BinUtil.GetUInt32(prelude, 12);
            timestampTicks = (flags & 1) != 0 ? BinUtil.GetInt64(prelude, 16) : 0;
        }
    }
}
