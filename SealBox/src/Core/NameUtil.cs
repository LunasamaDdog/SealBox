using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SealBox.Core
{
    /// <summary>文件名校验与路径冲突处理。</summary>
    public static class NameUtil
    {
        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

        /// <summary>清洗存储/还原用的文件名：去掉路径、非法字符、保留名，避免路径穿越。</summary>
        public static string SanitizeStoredName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "恢复的文件";

            string value = name;
            int slash = value.LastIndexOfAny(new[] { '\\', '/' });
            if (slash >= 0) value = value.Substring(slash + 1);

            var sb = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                bool bad = Array.IndexOf(Invalid, c) >= 0 || char.IsControl(c);
                sb.Append(bad ? '_' : c);
            }

            value = sb.ToString().Trim().TrimEnd('.');
            if (value.Length == 0) return "恢复的文件";

            string stem = Path.GetFileNameWithoutExtension(value);
            if (Reserved.Contains(stem)) value = "_" + value;

            return Truncate(value, 180);
        }

        /// <summary>按字符截断（不劈开代理项）。</summary>
        public static string Truncate(string value, int maxChars)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxChars) return value;
            int cut = maxChars;
            if (char.IsHighSurrogate(value[cut - 1])) cut--;
            return value.Substring(0, Math.Max(1, cut));
        }

        /// <summary>在指定目录下生成不冲突的文件名：name.ext、name (2).ext、name (3).ext …</summary>
        public static string UniquePath(string directory, string fileName)
        {
            if (string.IsNullOrEmpty(directory)) directory = ".";
            string candidate = Path.Combine(directory, fileName);
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            for (int i = 2; i < 10000; i++)
            {
                candidate = Path.Combine(directory, stem + " (" + i.ToString() + ")" + ext);
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
            return Path.Combine(directory, stem + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }

        /// <summary>校验用户输入的后缀，返回规范化结果（形如 ".dat"）。</summary>
        public static bool TryNormalizeExtension(string input, out string normalized, out string error)
        {
            normalized = null;
            error = null;

            string value = (input ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                error = "请填写加密后的文件后缀，例如 .dat";
                return false;
            }

            if (value == "." || value == "..")
            {
                error = "后缀不能只有点号。";
                return false;
            }

            if (value[0] != '.') value = "." + value;

            if (value.Length > 20)
            {
                error = "后缀过长（最多 20 个字符）。";
                return false;
            }

            foreach (char c in value)
            {
                if (Array.IndexOf(Invalid, c) >= 0 || char.IsControl(c))
                {
                    error = "后缀中包含非法字符：" + c;
                    return false;
                }
            }

            normalized = value;
            return true;
        }

        public static string FormatSize(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }
            if (unit == 0) return ((long)value).ToString() + " " + units[unit];
            return value.ToString(value >= 100 ? "0" : "0.0") + " " + units[unit];
        }
    }
}
