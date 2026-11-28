using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SealBox.Core
{
    /// <summary>密钥派生方式。</summary>
    public enum KdfMode : byte
    {
        Password = 1,
        KeyFile = 2,
        PasswordAndKeyFile = 3
    }

    /// <summary>
    /// 底层密码学原语。
    /// 设计要点：
    ///  - 对称加密：AES-256-CBC + PKCS7
    ///  - 完整性：HMAC-SHA256（Encrypt-then-MAC，独立密钥）
    ///  - 口令派生：PBKDF2-HMAC-SHA256，高迭代次数，16 字节随机盐
    ///  - 密钥文件派生：HKDF-SHA256（密钥文件本身是 256 位高熵随机数，无需慢哈希）
    ///  - 混合模式：先 PBKDF2 再与密钥文件做 HMAC 混合，两者缺一不可
    /// </summary>
    internal static class Crypto
    {
        public const int KeyLength = 32;   // AES-256
        public const int SaltLength = 16;
        public const int IvLength = 16;
        public const int TagLength = 32;   // HMAC-SHA256
        public const int HeaderLength = 40;
        public const int MasterLength = 32;

        /// <summary>口令模式默认迭代次数（约 0.2~0.6 秒/次，随机器而定）。</summary>
        public const int DefaultIterations = 600000;
        public const int MinIterations = 210000;
        public const int MaxIterations = 8000000;

        private static readonly byte[] Empty = new byte[0];

        public static byte[] RandomBytes(int count)
        {
            byte[] buffer = new byte[count];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buffer);
            }
            return buffer;
        }

        /// <summary>PBKDF2-HMAC-SHA256：优先使用 Windows CNG（bcrypt.dll）原生实现，失败时回退托管实现。</summary>
        public static byte[] Pbkdf2(byte[] password, byte[] salt, int iterations, int length)
        {
            byte[] native = Pbkdf2Native(password, salt, iterations, length);
            if (native != null) return native;

            using (var kdf = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256))
            {
                return kdf.GetBytes(length);
            }
        }

        /// <summary>调用 Windows CNG 的 BCryptDeriveKeyPBKDF2（速度约为托管实现的 10 倍以上）。</summary>
        private static byte[] Pbkdf2Native(byte[] password, byte[] salt, int iterations, int length)
        {
            IntPtr provider = IntPtr.Zero;
            try
            {
                if (BCryptOpenAlgorithmProvider(out provider, "SHA256", null, BcryptAlgHandleHmacFlag) != 0)
                {
                    return null;
                }

                byte[] derived = new byte[length];
                int status = BCryptDeriveKeyPBKDF2(provider, password, password.Length, salt, salt.Length,
                                                   (ulong)iterations, derived, derived.Length, 0);
                if (status != 0)
                {
                    Array.Clear(derived, 0, derived.Length);
                    return null;
                }
                return derived;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (provider != IntPtr.Zero)
                {
                    try { BCryptCloseAlgorithmProvider(provider, 0); } catch { }
                }
            }
        }

        public static bool NativePbkdf2Available
        {
            get
            {
                byte[] probe = Pbkdf2Native(new byte[] { 1 }, new byte[16], 1, 32);
                if (probe == null) return false;
                bool ok = false;
                using (var kdf = new Rfc2898DeriveBytes(new byte[] { 1 }, new byte[16], 1, HashAlgorithmName.SHA256))
                {
                    ok = CryptographicOperations.FixedTimeEquals(kdf.GetBytes(32), probe);
                }
                return ok;
            }
        }

        private const int BcryptAlgHandleHmacFlag = 0x00000008;

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        private static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string algorithmId,
                                                             string implementation, int flags);

        [DllImport("bcrypt.dll")]
        private static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm, int flags);

        [DllImport("bcrypt.dll")]
        private static extern int BCryptDeriveKeyPBKDF2(IntPtr algorithm, byte[] password, int passwordLength,
                                                        byte[] salt, int saltLength, ulong iterations,
                                                        byte[] derivedKey, int derivedKeyLength, int flags);

        public static byte[] HmacSha256(byte[] key, byte[] data)
        {
            using (var hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(data);
            }
        }

        public static byte[] Sha256(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(data);
            }
        }

        /// <summary>HKDF-SHA256（RFC 5869）：Extract + Expand。</summary>
        public static byte[] Hkdf(byte[] ikm, byte[] salt, string info, int length)
        {
            return Hkdf(ikm, salt, info == null ? new byte[0] : Encoding.UTF8.GetBytes(info), length);
        }

        public static byte[] Hkdf(byte[] ikm, byte[] salt, byte[] info, int length)
        {
            if (ikm == null || ikm.Length == 0) throw new ArgumentException("ikm 不能为空", "ikm");
            if (salt == null || salt.Length == 0) salt = new byte[32];
            byte[] prk = HmacSha256(salt, ikm);
            try
            {
                byte[] infoBytes = info == null ? new byte[0] : info;
                int blocks = (length + 31) / 32;
                byte[] okm = new byte[length];
                byte[] previous = Empty;
                int written = 0;
                using (var hmac = new HMACSHA256(prk))
                {
                    for (int i = 1; i <= blocks; i++)
                    {
                        byte[] input = new byte[previous.Length + infoBytes.Length + 1];
                        Buffer.BlockCopy(previous, 0, input, 0, previous.Length);
                        Buffer.BlockCopy(infoBytes, 0, input, previous.Length, infoBytes.Length);
                        input[input.Length - 1] = (byte)i;
                        byte[] t = hmac.ComputeHash(input);
                        Array.Clear(input, 0, input.Length);
                        int take = Math.Min(32, length - written);
                        Buffer.BlockCopy(t, 0, okm, written, take);
                        written += take;
                        previous = t;
                    }
                }
                if (previous != Empty) Array.Clear(previous, 0, previous.Length);
                return okm;
            }
            finally
            {
                Array.Clear(prk, 0, prk.Length);
            }
        }

        /// <summary>根据方式派生 64 字节主材料，拆成加密密钥与认证密钥。</summary>
        public static void DeriveKeys(KdfMode mode, byte[] passwordUtf8, byte[] keyFileMaster,
                                      byte[] salt, int iterations, out byte[] encKey, out byte[] macKey)
        {
            byte[] okm;
            switch (mode)
            {
                case KdfMode.Password:
                    if (passwordUtf8 == null || passwordUtf8.Length == 0) throw new SealBoxException("需要密码");
                    okm = Pbkdf2(passwordUtf8, salt, iterations, 64);
                    break;

                case KdfMode.KeyFile:
                    if (keyFileMaster == null || keyFileMaster.Length != MasterLength) throw new SealBoxException("需要有效的密钥文件");
                    okm = Hkdf(keyFileMaster, salt, "SealBox/keyfile/v2", 64);
                    break;

                case KdfMode.PasswordAndKeyFile:
                    if (passwordUtf8 == null || passwordUtf8.Length == 0) throw new SealBoxException("需要密码");
                    if (keyFileMaster == null || keyFileMaster.Length != MasterLength) throw new SealBoxException("需要有效的密钥文件");
                    byte[] pwHash = Pbkdf2(passwordUtf8, salt, iterations, 32);
                    byte[] mixed = HmacSha256(keyFileMaster, pwHash);
                    Array.Clear(pwHash, 0, pwHash.Length);
                    okm = Hkdf(mixed, salt, "SealBox/mixed/v2", 64);
                    Array.Clear(mixed, 0, mixed.Length);
                    break;

                default:
                    throw new SealBoxException("未知的密钥派生方式");
            }

            encKey = new byte[KeyLength];
            macKey = new byte[KeyLength];
            Buffer.BlockCopy(okm, 0, encKey, 0, KeyLength);
            Buffer.BlockCopy(okm, KeyLength, macKey, 0, KeyLength);
            Array.Clear(okm, 0, okm.Length);
        }

        /// <summary>常量时间比较（统一走 CryptographicOperations.FixedTimeEquals）。</summary>
        public static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            return CryptographicOperations.FixedTimeEquals(a, b);
        }

        /// <summary>
        /// v4 密钥派生：加密密钥与认证密钥使用不同的 HKDF info 做域分离，
        /// 两者独立派生并断言不相等。
        /// </summary>
        public static void DeriveKeysV4(KdfMode mode, byte[] passwordUtf8, byte[] keyFileMaster,
                                        byte[] salt, int iterations, out byte[] encKey, out byte[] macKey)
        {
            byte[] ikm = null;
            try
            {
                switch (mode)
                {
                    case KdfMode.Password:
                        if (passwordUtf8 == null || passwordUtf8.Length == 0) throw new SealBoxException("需要密码");
                        ikm = Pbkdf2(passwordUtf8, salt, iterations, KeyLength);
                        break;

                    case KdfMode.KeyFile:
                        if (keyFileMaster == null || keyFileMaster.Length != MasterLength)
                            throw new SealBoxException("需要有效的密钥文件");
                        ikm = new byte[KeyLength];
                        Buffer.BlockCopy(keyFileMaster, 0, ikm, 0, KeyLength);
                        break;

                    case KdfMode.PasswordAndKeyFile:
                        if (passwordUtf8 == null || passwordUtf8.Length == 0) throw new SealBoxException("需要密码");
                        if (keyFileMaster == null || keyFileMaster.Length != MasterLength)
                            throw new SealBoxException("需要有效的密钥文件");
                        byte[] passwordBlock = Pbkdf2(passwordUtf8, salt, iterations, KeyLength);
                        ikm = HmacSha256(keyFileMaster, passwordBlock);
                        Array.Clear(passwordBlock, 0, passwordBlock.Length);
                        break;

                    default:
                        throw new SealBoxException("未知的密钥派生方式");
                }

                encKey = Hkdf(ikm, salt, "SealBox/v4/enc", KeyLength);
                macKey = Hkdf(ikm, salt, "SealBox/v4/mac", KeyLength);

                if (CryptographicOperations.FixedTimeEquals(encKey, macKey))
                {
                    Array.Clear(encKey, 0, encKey.Length);
                    Array.Clear(macKey, 0, macKey.Length);
                    encKey = null;
                    macKey = null;
                    throw new SealBoxException("密钥派生异常（加密密钥与认证密钥相同）。");
                }
            }
            finally
            {
                if (ikm != null) Array.Clear(ikm, 0, ikm.Length);
            }
        }

        public static int ClampIterations(int value)
        {
            if (value < MinIterations) return MinIterations;
            if (value > MaxIterations) return MaxIterations;
            return value;
        }

        public static void Wipe(byte[] data)
        {
            if (data != null) Array.Clear(data, 0, data.Length);
        }
    }
}
