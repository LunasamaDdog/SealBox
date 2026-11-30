using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SealBox.Core
{
    /// <summary>
    /// 旧版 v3 容器的写入口（<b>仅供自检使用</b>）。
    ///
    /// 与 v4 的差异（正是本轮安全复核要修的两点）：
    ///   1) 密钥派生：从同一条 64 字节材料里切分加密/认证密钥（没有用不同 HKDF info 做域分离）；
    ///   2) 填充：块尾用固定字节补齐到 16 的倍数，而不是 PKCS#7。
    /// 读路径保持不变，用来证明"升级后旧密文仍可解密"。
    /// </summary>
    internal static class LegacyV3
    {
        public const byte FormatVersion = 3;

        public static void EncryptFile(string sourcePath, string destPath, string password, byte[] keyFileMaster,
                                       int chunkSize, int iterations, string storedName,
                                       ProgressHandler progress, CancellationToken token)
        {
            EncryptFile(sourcePath, destPath, password, keyFileMaster, chunkSize, iterations, storedName,
                        3, progress, token);
        }

        /// <summary>version = 3（固定补齐）或 4（域分离 + PKCS#7）。</summary>
        public static void EncryptFile(string sourcePath, string destPath, string password, byte[] keyFileMaster,
                                       int chunkSize, int iterations, string storedName, int version,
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
            if (nameBytes.Length > 240) nameBytes = Encoding.UTF8.GetBytes(NameUtil.Truncate(NameUtil.SanitizeStoredName(name), 64));

            byte[] salt = Crypto.RandomBytes(Crypto.SaltLength);
            byte[] iv = Crypto.RandomBytes(Crypto.IvLength);

            byte[] prelude = new byte[24 + nameBytes.Length];
            prelude[0] = 2;
            prelude[1] = 0;
            prelude[2] = (byte)(nameBytes.Length & 0xFF);
            prelude[3] = (byte)((nameBytes.Length >> 8) & 0xFF);
            BinUtil.PutInt64(prelude, 4, originalSize);
            BinUtil.PutUInt32(prelude, 12, 0);
            BinUtil.PutInt64(prelude, 16, 0);
            Buffer.BlockCopy(nameBytes, 0, prelude, 24, nameBytes.Length);

            long totalPlain = prelude.Length + originalSize;
            long chunkCount = (totalPlain + chunkSize - 1) / chunkSize;

            byte[] header = new byte[Container.HeaderLength];
            Buffer.BlockCopy(salt, 0, header, 0, 16);
            Buffer.BlockCopy(iv, 0, header, 16, 16);
            header[32] = (byte)version;
            header[33] = (byte)mode;
            header[34] = 0;
            header[35] = 0;
            BinUtil.PutUInt32(header, 36, (uint)effectiveIterations);
            BinUtil.PutUInt32(header, 40, (uint)chunkSize);
            BinUtil.PutUInt32(header, 44, (uint)chunkCount);

            byte[] encKey = null;
            byte[] macKey = null;
            if (version >= 4)
                Crypto.DeriveKeysV4(mode, passwordBytes, keyFileMaster, salt, effectiveIterations, out encKey, out macKey);
            else
                Crypto.DeriveKeys(mode, passwordBytes, keyFileMaster, salt, effectiveIterations, out encKey, out macKey);

            string tempPath = destPath + ".part-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            bool completed = false;
            try
            {
                using (var source = new FileStream(BinUtil.LongPath(sourcePath), FileMode.Open, FileAccess.Read,
                                                   FileShare.Read, 1024 * 1024, FileOptions.SequentialScan))
                using (var output = new FileStream(BinUtil.LongPath(tempPath), FileMode.Create, FileAccess.Write,
                                                   FileShare.None, 1024 * 1024, FileOptions.SequentialScan))
                using (var aes = Aes.Create())
                {
                    output.Write(header, 0, header.Length);
                    aes.Key = encKey;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.None;

                    byte[] plainBuffer = new byte[chunkSize + 16];
                    byte[] cipherBuffer = new byte[chunkSize + 16];
                    byte[] previousCipher = null;
                    long position = 0;
                    long index = 0;

                    while (position < totalPlain)
                    {
                        token.ThrowIfCancellationRequested();
                        int want = (int)Math.Min(chunkSize, totalPlain - position);
                        Array.Clear(plainBuffer, 0, plainBuffer.Length);

                        int filled = 0;
                        if (position < prelude.Length)
                        {
                            int take = (int)Math.Min(prelude.Length - position, want);
                            Buffer.BlockCopy(prelude, (int)position, plainBuffer, 0, take);
                            filled = take;
                        }
                        while (filled < want)
                        {
                            int read = source.Read(plainBuffer, filled, want - filled);
                            if (read <= 0) throw new SealBoxException("源文件被截断。");
                            filled += read;
                        }

                        bool isLast = position + want >= totalPlain;
                        int cipherLength;
                        if (version >= 4)
                        {
                            cipherLength = ((want / 16) + 1) * 16;   // PKCS#7
                            byte padValue = (byte)(cipherLength - want);
                            for (int k = want; k < cipherLength; k++) plainBuffer[k] = padValue;
                        }
                        else
                        {
                            cipherLength = ((want + 15) / 16) * 16;   // v3：固定字节补齐
                            for (int k = want; k < cipherLength; k++) plainBuffer[k] = (byte)(k - want);
                        }

                        aes.IV = index == 0 ? iv : previousCipher;
                        int produced;
                        using (ICryptoTransform encryptor = aes.CreateEncryptor())
                        {
                            produced = encryptor.TransformBlock(plainBuffer, 0, cipherLength, cipherBuffer, 0);
                        }
                        if (produced != cipherLength) throw new SealBoxException("加密失败。");

                        byte[] tag = Container.ComputeChunkTag(macKey, header, index, isLast, cipherBuffer, cipherLength);
                        output.Write(cipherBuffer, 0, cipherLength);
                        output.Write(tag, 0, tag.Length);

                        previousCipher = new byte[16];
                        Buffer.BlockCopy(cipherBuffer, cipherLength - 16, previousCipher, 0, 16);

                        position += want;
                        index++;
                        if (progress != null) progress(position, totalPlain);
                    }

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
    }
}
