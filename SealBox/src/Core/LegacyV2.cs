using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SealBox.Core
{
    /// <summary>
    /// 旧版 v2 容器（40 字节头 + 单段 AES-256-CBC/PKCS7 密文 + 末尾 32 字节 HMAC）。
    /// 保留这段代码有两个目的：
    ///   1) 让旧版本生成的密文继续可以解密（格式与 v1.0 完全一致）；
    ///   2) 自检里现场生成 v2 密文，确保“向后兼容”这条路一直被验证。
    /// </summary>
    internal static class LegacyV2
    {
        public const int HeaderLength = 40;
        private const int TagLength = 32;

        // ============================================================ 解密

        public static DecryptResult DecryptFile(string sourcePath, string outputDirectory, string password,
                                                byte[] keyFileMaster, bool allowPartial, bool restoreTimestamp,
                                                ProgressHandler progress, CancellationToken token)
        {
            ContainerInfo probe = Container.Probe(sourcePath);
            if (!probe.Valid) throw new SealBoxException(probe.Problem);

            KdfMode mode = probe.Mode;
            bool needsPassword = mode == KdfMode.Password || mode == KdfMode.PasswordAndKeyFile;
            bool needsKeyFile = mode == KdfMode.KeyFile || mode == KdfMode.PasswordAndKeyFile;
            byte[] passwordBytes = string.IsNullOrEmpty(password) ? null : Encoding.UTF8.GetBytes(password);

            if (needsPassword && (passwordBytes == null || passwordBytes.Length == 0))
                throw new SealBoxException("该文件需要密码。");
            if (needsKeyFile && (keyFileMaster == null || keyFileMaster.Length != Crypto.MasterLength))
                throw new SealBoxException("该文件需要密钥文件。");
            if (string.IsNullOrEmpty(outputDirectory))
                outputDirectory = Path.GetDirectoryName(Path.GetFullPath(sourcePath));

            long fileLength = new FileInfo(sourcePath).Length;
            long cipherLength = fileLength - HeaderLength - TagLength;

            byte[] header = new byte[HeaderLength];
            byte[] tag = new byte[TagLength];
            byte[] salt = new byte[Crypto.SaltLength];
            byte[] iv = new byte[Crypto.IvLength];
            byte[] encKey = null;
            byte[] macKey = null;
            string outputPath = null;
            bool completed = false;

            try
            {
                using (var input = new FileStream(BinUtil.LongPath(sourcePath), FileMode.Open, FileAccess.Read,
                                                  FileShare.Read, 1024 * 1024, FileOptions.SequentialScan))
                {
                    BinUtil.ReadExact(input, header, 0, HeaderLength);
                    Buffer.BlockCopy(header, 0, salt, 0, Crypto.SaltLength);
                    Buffer.BlockCopy(header, 16, iv, 0, Crypto.IvLength);

                    int iterations = mode == KdfMode.KeyFile ? 0 : CheckIterations(header);
                    Crypto.DeriveKeys(mode, passwordBytes, keyFileMaster, salt, iterations, out encKey, out macKey);

                    // 第一遍：只校验 HMAC（密码错时不会产生任何明文）
                    input.Position = fileLength - TagLength;
                    BinUtil.ReadExact(input, tag, 0, TagLength);
                    input.Position = 0;
                    BinUtil.ReadExact(input, header, 0, HeaderLength);

                    using (var hmac = new HMACSHA256(macKey))
                    {
                        hmac.TransformBlock(header, 0, HeaderLength, null, 0);
                        byte[] buffer = new byte[1024 * 1024];
                        long remaining = cipherLength;
                        long done = 0;
                        while (remaining > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            int want = (int)Math.Min(buffer.Length, remaining);
                            int read = input.Read(buffer, 0, want);
                            if (read <= 0) throw new SealBoxException("文件已损坏（意外的文件结尾）。");
                            hmac.TransformBlock(buffer, 0, read, null, 0);
                            remaining -= read;
                            done += read;
                            if (progress != null) progress(done, cipherLength * 2);
                        }
                        hmac.TransformFinalBlock(new byte[0], 0, 0);
                        if (!CryptographicOperations.FixedTimeEquals(hmac.Hash, tag))
                            throw new SealBoxException("密码 / 密钥文件不正确，或文件已被修改、损坏。");
                    }

                    // 第二遍：解密
                    input.Position = HeaderLength;
                    using (var limited = new RangeReadStream(input, cipherLength))
                    using (var aes = Aes.Create())
                    {
                        aes.Key = encKey;
                        aes.IV = iv;
                        aes.Mode = CipherMode.CBC;
                        aes.Padding = PaddingMode.PKCS7;

                        using (ICryptoTransform decryptor = aes.CreateDecryptor())
                        using (var cs = new CryptoStream(limited, decryptor, CryptoStreamMode.Read))
                        {
                            byte[] plainHeader = new byte[16];
                            BinUtil.ReadExact(cs, plainHeader, 0, 16);
                            if (plainHeader[0] != 1) throw new SealBoxException("文件内部版本不受支持。");

                            int nameLength = plainHeader[2] | (plainHeader[3] << 8);
                            long originalSize = BinUtil.GetInt64(plainHeader, 4);
                            long padLength = BinUtil.GetUInt32(plainHeader, 12);
                            if (nameLength < 0 || nameLength > 240) throw new SealBoxException("文件头异常。");
                            if (originalSize < 0) throw new SealBoxException("文件头异常。");
                            if (padLength < 0 || padLength > int.MaxValue) throw new SealBoxException("文件头异常。");

                            byte[] nameBytes = new byte[nameLength];
                            if (nameLength > 0) BinUtil.ReadExact(cs, nameBytes, 0, nameLength);
                            string originalName = NameUtil.SanitizeStoredName(Encoding.UTF8.GetString(nameBytes));
                            if (padLength > 0) BinUtil.SkipExact(cs, padLength, token);

                            Directory.CreateDirectory(outputDirectory);
                            outputPath = NameUtil.UniquePath(outputDirectory, originalName);

                            using (var output = new FileStream(BinUtil.LongPath(outputPath), FileMode.CreateNew,
                                                               FileAccess.Write, FileShare.None, 1024 * 1024,
                                                               FileOptions.SequentialScan))
                            {
                                byte[] buffer = new byte[1024 * 1024];
                                long remaining = originalSize;
                                long done = 0;
                                while (remaining > 0)
                                {
                                    token.ThrowIfCancellationRequested();
                                    int want = (int)Math.Min(buffer.Length, remaining);
                                    int read = cs.Read(buffer, 0, want);
                                    if (read <= 0) throw new SealBoxException("解密数据不完整，文件可能已损坏。");
                                    output.Write(buffer, 0, read);
                                    remaining -= read;
                                    done += read;
                                    if (progress != null)
                                        progress(cipherLength + done, cipherLength * 2);
                                }
                                output.Flush(true);
                            }

                            if (restoreTimestamp)
                            {
                                try { File.SetLastWriteTimeUtc(outputPath, new FileInfo(sourcePath).LastWriteTimeUtc); }
                                catch { }
                            }

                            completed = true;
                            if (progress != null) progress(cipherLength * 2, cipherLength * 2);

                            return new DecryptResult
                            {
                                OutputPath = outputPath,
                                OriginalName = originalName,
                                Size = originalSize
                            };
                        }
                    }
                }
            }
            catch (CryptographicException ex)
            {
                throw new SealBoxException("密码 / 密钥文件不正确，或文件已被修改、损坏。", ex);
            }
            finally
            {
                Crypto.Wipe(encKey);
                Crypto.Wipe(macKey);
                Crypto.Wipe(passwordBytes);
                if (!completed) BinUtil.SecureDelete(outputPath, token);
            }
        }

        // ============================================================ 加密（仅供自检）

        public static void EncryptFile(string sourcePath, string destPath, string password, byte[] keyFileMaster,
                                       int iterations, bool padTo4096, string storedName,
                                       ProgressHandler progress, CancellationToken token)
        {
            KdfMode mode;
            if (!string.IsNullOrEmpty(password) && keyFileMaster != null) mode = KdfMode.PasswordAndKeyFile;
            else if (keyFileMaster != null) mode = KdfMode.KeyFile;
            else if (!string.IsNullOrEmpty(password)) mode = KdfMode.Password;
            else throw new SealBoxException("必须提供密码或密钥文件");

            byte[] passwordBytes = string.IsNullOrEmpty(password) ? null : Encoding.UTF8.GetBytes(password);
            int effectiveIterations = mode == KdfMode.KeyFile ? 0 : Crypto.ClampIterations(iterations);

            FileInfo sourceInfo = new FileInfo(sourcePath);
            long originalSize = sourceInfo.Length;
            string name = string.IsNullOrEmpty(storedName) ? sourceInfo.Name : storedName;
            byte[] nameBytes = Encoding.UTF8.GetBytes(NameUtil.SanitizeStoredName(name));

            long padLength = 0;
            if (padTo4096)
            {
                long remainder = originalSize % 4096;
                if (remainder != 0) padLength = 4096 - remainder;
            }

            byte[] salt = Crypto.RandomBytes(Crypto.SaltLength);
            byte[] iv = Crypto.RandomBytes(Crypto.IvLength);

            byte[] header = new byte[HeaderLength];
            Buffer.BlockCopy(salt, 0, header, 0, 16);
            Buffer.BlockCopy(iv, 0, header, 16, 16);
            header[32] = 2;
            header[33] = (byte)mode;
            header[34] = (byte)(padTo4096 ? 1 : 0);
            header[35] = 0;
            BinUtil.PutUInt32(header, 36, (uint)effectiveIterations);

            byte[] plainHeader = new byte[16];
            plainHeader[0] = 1;
            plainHeader[1] = 0;
            plainHeader[2] = (byte)(nameBytes.Length & 0xFF);
            plainHeader[3] = (byte)((nameBytes.Length >> 8) & 0xFF);
            BinUtil.PutInt64(plainHeader, 4, originalSize);
            BinUtil.PutUInt32(plainHeader, 12, (uint)padLength);

            byte[] encKey = null;
            byte[] macKey = null;
            Crypto.DeriveKeys(mode, passwordBytes, keyFileMaster, salt, effectiveIterations, out encKey, out macKey);

            string tempPath = destPath + ".part-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            bool completed = false;
            try
            {
                using (var output = new FileStream(BinUtil.LongPath(tempPath), FileMode.Create, FileAccess.Write,
                                                   FileShare.None, 1024 * 1024, FileOptions.SequentialScan))
                using (var hmac = new HMACSHA256(macKey))
                using (var aes = Aes.Create())
                {
                    output.Write(header, 0, header.Length);
                    hmac.TransformBlock(header, 0, header.Length, null, 0);

                    aes.Key = encKey;
                    aes.IV = iv;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;

                    using (ICryptoTransform encryptor = aes.CreateEncryptor())
                    using (var sink = new HmacSink(output, hmac))
                    using (var cs = new CryptoStream(sink, encryptor, CryptoStreamMode.Write))
                    {
                        cs.Write(plainHeader, 0, plainHeader.Length);
                        cs.Write(nameBytes, 0, nameBytes.Length);
                        if (padLength > 0)
                        {
                            byte[] pad = new byte[padLength];
                            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(pad);
                            cs.Write(pad, 0, pad.Length);
                        }

                        using (var input = new FileStream(BinUtil.LongPath(sourcePath), FileMode.Open,
                                                          FileAccess.Read, FileShare.Read, 1024 * 1024,
                                                          FileOptions.SequentialScan))
                        {
                            byte[] buffer = new byte[1024 * 1024];
                            long done = 0;
                            while (true)
                            {
                                token.ThrowIfCancellationRequested();
                                int read = input.Read(buffer, 0, buffer.Length);
                                if (read <= 0) break;
                                cs.Write(buffer, 0, read);
                                done += read;
                                if (progress != null && originalSize > 0) progress(done, originalSize);
                            }
                        }

                        cs.FlushFinalBlock();
                    }

                    hmac.TransformFinalBlock(new byte[0], 0, 0);
                    output.Write(hmac.Hash, 0, TagLength);
                    output.Flush(true);
                }

                if (File.Exists(destPath))
                {
                    File.SetAttributes(destPath, FileAttributes.Normal);
                    File.Delete(destPath);
                }
                File.Move(tempPath, destPath);
                completed = true;
            }
            finally
            {
                Crypto.Wipe(encKey);
                Crypto.Wipe(macKey);
                Crypto.Wipe(passwordBytes);
                if (!completed) BinUtil.SecureDelete(tempPath, token);
            }
        }

        private static int CheckIterations(byte[] header)
        {
            long value = BinUtil.GetUInt32(header, 36);
            if (value < Crypto.MinIterations || value > Crypto.MaxIterations)
                throw new SealBoxException("文件头损坏（迭代次数异常）。");
            return (int)value;
        }

        /// <summary>写入时同步喂给 HMAC 的流包装（v2 专用）。</summary>
        private sealed class HmacSink : Stream
        {
            private readonly Stream _inner;
            private readonly HMAC _hmac;

            public HmacSink(Stream inner, HMAC hmac)
            {
                _inner = inner;
                _hmac = hmac;
            }

            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position
            {
                get { throw new NotSupportedException(); }
                set { throw new NotSupportedException(); }
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                _hmac.TransformBlock(buffer, offset, count, null, 0);
                _inner.Write(buffer, offset, count);
            }

            public override void Flush() { _inner.Flush(); }
            public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
        }
    }
}
