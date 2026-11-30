using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SealBox.Core
{
    /// <summary>
    /// 密钥文件（纯文本格式，便于备份 / 抄写 / 云盘同步）：
    ///
    /// -----BEGIN SEALBOX KEY-----
    /// version: 1
    /// id: 3F7A-C21D
    /// label: 我的密钥
    /// created: 2025-01-01 12:00:00
    /// key: (base64，32 字节随机数)
    /// check: (base64，密钥 SHA-256 前 8 字节，用于校验文件未损坏)
    /// -----END SEALBOX KEY-----
    ///
    /// 说明：密钥文件本身就是密钥，请像保险柜钥匙一样保管；
    /// 丢失后无法通过任何方式恢复数据（没有后门、没有找回通道）。
    /// </summary>
    public static class KeyFile
    {
        public const string BeginMarker = "-----BEGIN SEALBOX KEY-----";
        public const string EndMarker = "-----END SEALBOX KEY-----";
        private const byte Version = 1;

        public static byte[] NewMaster()
        {
            return Crypto.RandomBytes(Crypto.MasterLength);
        }

        /// <summary>密钥指纹：SHA-256 前 4 字节，形如 "3F7A-C21D"。</summary>
        public static string Fingerprint(byte[] master)
        {
            if (master == null || master.Length != Crypto.MasterLength) return "----";
            byte[] hash = Crypto.Sha256(master);
            string hex = BitConverter.ToString(hash, 0, 4).Replace("-", string.Empty).ToUpperInvariant();
            Crypto.Wipe(hash);
            return hex.Substring(0, 4) + "-" + hex.Substring(4, 4);
        }

        public static string DefaultFileName(byte[] master)
        {
            return "SealBox-Key-" + Fingerprint(master).Replace("-", string.Empty) + ".key";
        }

        public static void Save(string path, byte[] master, string label)
        {
            if (master == null || master.Length != Crypto.MasterLength)
                throw new SealBoxException("密钥数据无效。");

            byte[] hash = Crypto.Sha256(master);
            byte[] check = new byte[8];
            Buffer.BlockCopy(hash, 0, check, 0, 8);
            Crypto.Wipe(hash);

            var sb = new StringBuilder();
            sb.AppendLine(BeginMarker);
            sb.AppendLine("version: " + Version.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("id: " + Fingerprint(master));
            sb.AppendLine("label: " + (string.IsNullOrEmpty(label) ? "SealBox Key" : label.Trim()));
            sb.AppendLine("created: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("algorithm: AES-256 / ChaCha20 (加密方案由密文自身决定) + HKDF-SHA256");
            sb.AppendLine("key: " + Convert.ToBase64String(master));
            sb.AppendLine("check: " + Convert.ToBase64String(check));
            sb.AppendLine(EndMarker);

            string directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static byte[] Load(string path)
        {
            string error;
            byte[] master;
            if (!TryLoad(path, out master, out error))
                throw new SealBoxException(error);
            return master;
        }

        public static bool TryLoad(string path, out byte[] master, out string error)
        {
            master = null;
            error = null;

            string text;
            try
            {
                FileInfo info = new FileInfo(path);
                if (!info.Exists)
                {
                    error = "密钥文件不存在：" + path;
                    return false;
                }
                if (info.Length > 16 * 1024 * 1024)
                {
                    error = "这不是本程序的密钥文件（文件过大）。";
                    return false;
                }
                text = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                error = "无法读取密钥文件：" + ex.Message;
                return false;
            }

            string keyValue = null;
            string checkValue = null;

            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim('\r', ' ', '\t');
                if (line.Length == 0 || line[0] == '#') continue;

                int colon = line.IndexOf(':');
                if (colon <= 0) continue;

                string name = line.Substring(0, colon).Trim().ToLowerInvariant();
                string value = line.Substring(colon + 1).Trim();

                if (name == "key") keyValue = value;
                else if (name == "check") checkValue = value;
            }

            if (keyValue == null)
            {
                error = "不是有效的密钥文件（缺少 key 字段）。";
                return false;
            }

            byte[] decoded;
            try
            {
                decoded = Convert.FromBase64String(keyValue);
            }
            catch
            {
                error = "密钥文件已损坏（key 字段不是有效的 Base64）。";
                return false;
            }

            if (decoded.Length != Crypto.MasterLength)
            {
                Crypto.Wipe(decoded);
                error = "密钥文件长度不正确（需要 32 字节）。";
                return false;
            }

            if (checkValue != null)
            {
                try
                {
                    byte[] check = Convert.FromBase64String(checkValue);
                    byte[] hash = Crypto.Sha256(decoded);
                    byte[] expect = new byte[8];
                    Buffer.BlockCopy(hash, 0, expect, 0, 8);
                    Crypto.Wipe(hash);
                    bool ok = CryptographicOperations.FixedTimeEquals(check, expect);
                    Crypto.Wipe(expect);
                    if (!ok)
                    {
                        Crypto.Wipe(decoded);
                        error = "密钥文件校验失败，文件可能已被修改或损坏。";
                        return false;
                    }
                }
                catch
                {
                    // check 字段损坏不影响使用
                }
            }

            master = decoded;
            return true;
        }
    }
}
