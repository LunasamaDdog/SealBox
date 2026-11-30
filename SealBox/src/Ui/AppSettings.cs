using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using SealBox.Core;

namespace SealBox.Ui
{
    /// <summary>
    /// 便携配置：写在 exe 同目录的 SealBox.ini。
    /// 程序本身不写注册表；ini 写不进去（只读目录）时静默降级为「不记忆」。
    /// </summary>
    internal sealed class AppSettings
    {
        public Lang Language = Lang.ZhCN;
        public int Iterations = Crypto.DefaultIterations;
        public SizeMasking Masking = SizeMasking.MiB1;
        public int ChunkSize = Container.DefaultChunkSize;
        public TimestampDisguise Disguise = TimestampDisguise.Now;
        /// <summary>默认加密方案（加密页可随时切换）。</summary>
        public CipherSuite Suite = CipherSuite.Aes256Gcm;
        public bool RestoreTimestamp = true;
        public bool RememberLast = true;
        public bool WarnOnClose = true;
        public bool WeakPasswordWarn = true;
        public bool AllowPartialRecovery = false;   // 默认关闭：损坏的密文不产出部分明文
        public string LastExtension = ".dat";
        public string LastOutputDir = string.Empty;
        public string WindowTitle = string.Empty;

        public readonly Dictionary<string, string> Hotkeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly KeyValuePair<string, string>[] DefaultHotkeys =
        {
            new KeyValuePair<string, string>("addFiles", "Ctrl+O"),
            new KeyValuePair<string, string>("start", "Ctrl+Enter"),
            new KeyValuePair<string, string>("cancel", "Esc"),
            new KeyValuePair<string, string>("page1", "Ctrl+1"),
            new KeyValuePair<string, string>("page2", "Ctrl+2"),
            new KeyValuePair<string, string>("page3", "Ctrl+3"),
            new KeyValuePair<string, string>("page4", "Ctrl+4"),
            new KeyValuePair<string, string>("openFolder", "Ctrl+E")
        };

        public static readonly string[] HotkeyActions = { "addFiles", "start", "cancel", "page1", "page2", "page3", "page4", "openFolder" };

        public AppSettings()
        {
            ResetHotkeys();
        }

        public void ResetHotkeys()
        {
            Hotkeys.Clear();
            foreach (KeyValuePair<string, string> pair in DefaultHotkeys) Hotkeys[pair.Key] = pair.Value;
        }

        public string GetHotkey(string action)
        {
            string value;
            return Hotkeys.TryGetValue(action, out value) ? value : string.Empty;
        }

        public static string IniPath
        {
            get
            {
                try
                {
                    string dir = AppDomain.CurrentDomain.BaseDirectory;
                    if (string.IsNullOrEmpty(dir)) return null;
                    return Path.Combine(dir, "SealBox.ini");
                }
                catch { return null; }
            }
        }

        public static AppSettings Load()
        {
            var settings = new AppSettings();
            try
            {
                string path = IniPath;
                if (path == null || !File.Exists(path))
                {
                    // 没有 ini 时也要应用界面自检指定的语言
                    if (LanguageOverride.HasValue) settings.Language = LanguageOverride.Value;
                    settings.NormalizeSuite();
                    return settings;
                }

                foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    int equals = line.IndexOf('=');
                    if (equals <= 0) continue;

                    string key = line.Substring(0, equals).Trim();
                    string value = line.Substring(equals + 1).Trim();
                    settings.Apply(key, value);
                }
            }
            catch { }
            if (LanguageOverride.HasValue) settings.Language = LanguageOverride.Value;
            settings.NormalizeSuite();
            return settings;
        }

        /// <summary>界面自检用：强制指定语言，忽略 ini 里的设置。</summary>
        public static Lang? LanguageOverride;

        private void Apply(string key, string value)
        {
            switch (key.ToLowerInvariant())
            {
                case "language": Language = L.Parse(value); break;
                case "iterations": Iterations = ParseInt(value, Iterations); break;
                case "masking": Masking = ParseMasking(value); break;
                case "chunksize": ChunkSize = ParseInt(value, ChunkSize); break;
                case "disguise": Disguise = ParseDisguise(value); break;
                case "suite":
                case "cipher":
                case "algorithm": Suite = ParseSuite(value); break;
                case "restoretimestamp": RestoreTimestamp = ParseBool(value, RestoreTimestamp); break;
                case "rememberlast": RememberLast = ParseBool(value, RememberLast); break;
                case "warnonclose": WarnOnClose = ParseBool(value, WarnOnClose); break;
                case "weakpasswordwarn": WeakPasswordWarn = ParseBool(value, WeakPasswordWarn); break;
                case "allowpartialrecovery": AllowPartialRecovery = ParseBool(value, AllowPartialRecovery); break;
                case "lastextension": LastExtension = string.IsNullOrEmpty(value) ? ".dat" : value; break;
                case "lastoutputdir": LastOutputDir = value; break;
                case "title": WindowTitle = value; break;
                case "defaultextension": if (string.IsNullOrEmpty(LastExtension)) LastExtension = value; break;
                default:
                    if (key.StartsWith("hotkey.", StringComparison.OrdinalIgnoreCase))
                    {
                        string action = key.Substring(7);
                        if (Array.IndexOf(HotkeyActions, action) >= 0) Hotkeys[action] = value;
                    }
                    break;
            }
        }

        public void Save()
        {
            try
            {
                string path = IniPath;
                if (path == null) return;

                var sb = new StringBuilder();
                sb.AppendLine("# SealBox 便携配置（可删除，程序会自动重建）");
                sb.AppendLine("language=" + L.Code(Language));
                sb.AppendLine("iterations=" + Iterations.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("masking=" + Masking.ToString());
                sb.AppendLine("chunkSize=" + ChunkSize.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("disguise=" + Disguise.ToString());
                sb.AppendLine("suite=" + SuiteName(Suite));
                sb.AppendLine("restoreTimestamp=" + (RestoreTimestamp ? "1" : "0"));
                sb.AppendLine("rememberLast=" + (RememberLast ? "1" : "0"));
                sb.AppendLine("warnOnClose=" + (WarnOnClose ? "1" : "0"));
                sb.AppendLine("weakPasswordWarn=" + (WeakPasswordWarn ? "1" : "0"));
                sb.AppendLine("allowPartialRecovery=" + (AllowPartialRecovery ? "1" : "0"));
                if (RememberLast)
                {
                    sb.AppendLine("lastExtension=" + LastExtension);
                    sb.AppendLine("lastOutputDir=" + LastOutputDir);
                }
                if (!string.IsNullOrEmpty(WindowTitle)) sb.AppendLine("title=" + WindowTitle);
                foreach (string action in HotkeyActions)
                {
                    sb.AppendLine("hotkey." + action + "=" + GetHotkey(action));
                }

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }


        private static int ParseInt(string value, int fallback)
        {
            int parsed;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }

        private static bool ParseBool(string value, bool fallback)
        {
            if (string.IsNullOrEmpty(value)) return fallback;
            string v = value.Trim().ToLowerInvariant();
            if (v == "1" || v == "true" || v == "yes" || v == "on") return true;
            if (v == "0" || v == "false" || v == "no" || v == "off") return false;
            return fallback;
        }

        private static SizeMasking ParseMasking(string value)
        {
            SizeMasking parsed;
            return Enum.TryParse(value, true, out parsed) ? parsed : SizeMasking.MiB1;
        }

        private static TimestampDisguise ParseDisguise(string value)
        {
            TimestampDisguise parsed;
            return Enum.TryParse(value, true, out parsed) ? parsed : TimestampDisguise.Now;
        }

        // ---------------------------------------------------------------- 加密方案

        /// <summary>ini 里写英文标识，便于阅读与跨语言迁移。</summary>
        public static string SuiteName(CipherSuite suite)
        {
            switch (suite)
            {
                case CipherSuite.Aes256Gcm: return "gcm";
                case CipherSuite.ChaCha20Poly1305: return "chacha";
                default: return "aes";
            }
        }

        public static CipherSuite ParseSuite(string value)
        {
            switch ((value ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "gcm":
                case "aes-256-gcm":
                case "aes256gcm": return CipherSuite.Aes256Gcm;
                case "chacha":
                case "chacha20":
                case "chacha20poly1305":
                case "chacha20-poly1305": return CipherSuite.ChaCha20Poly1305;
                case "aes":
                case "cbc":
                case "aes-cbc":
                case "aes-cbc-hmac": return CipherSuite.AesCbcHmac;
                default: return CipherSuite.Aes256Gcm;
            }
        }

        /// <summary>当前系统支持的方案（顺序即下拉框顺序）。</summary>
        public static CipherSuite[] AvailableSuites()
        {
            var list = new List<CipherSuite>();
            if (Container.IsSuiteAvailable(CipherSuite.Aes256Gcm)) list.Add(CipherSuite.Aes256Gcm);
            if (Container.IsSuiteAvailable(CipherSuite.ChaCha20Poly1305)) list.Add(CipherSuite.ChaCha20Poly1305);
            list.Add(CipherSuite.AesCbcHmac);
            return list.ToArray();
        }

        /// <summary>把当前设置修正为该系统上可用的方案。</summary>
        public void NormalizeSuite()
        {
            if (Container.IsSuiteAvailable(Suite)) return;
            Suite = Container.StrongestAvailableSuite();
        }

        public static string SuiteLabel(CipherSuite suite)
        {
            switch (suite)
            {
                case CipherSuite.Aes256Gcm: return L.T("enc.suite.gcm");
                case CipherSuite.ChaCha20Poly1305: return L.T("enc.suite.chacha");
                default: return L.T("enc.suite.aes");
            }
        }

        public static string SuiteNote(CipherSuite suite)
        {
            switch (suite)
            {
                case CipherSuite.Aes256Gcm: return L.T("enc.suite.note.gcm");
                case CipherSuite.ChaCha20Poly1305: return L.T("enc.suite.note.chacha");
                default: return L.T("enc.suite.note.aes");
            }
        }

        /// <summary>摘要行里的短名称。</summary>
        public string SuiteShortName()
        {
            switch (Suite)
            {
                case CipherSuite.Aes256Gcm: return "AES-256-GCM";
                case CipherSuite.ChaCha20Poly1305: return "ChaCha20-Poly1305";
                default: return "AES-256-CBC+HMAC";
            }
        }


        /// <summary>摘要行用的短名称（"大小掩盖 1 MB" 比 "1 MB 档位" 省地方）。</summary>
        public string MaskingShortName()
        {
            switch (Masking)
            {
                case SizeMasking.None: return L.T("set.mask.none.short");
                case SizeMasking.MiB4: return "4 MB";
                case SizeMasking.MiB16: return "16 MB";
                case SizeMasking.Pow2: return "2^n";
                default: return "1 MB";
            }
        }

        public string IterationsShortName()
        {
            if (Iterations >= 2400000) return "2400k";
            if (Iterations >= 1200000) return "1200k";
            return "600k";
        }        public string MaskingName(SizeMasking masking)
        {
            switch (masking)
            {
                case SizeMasking.None: return L.T("set.mask.none");
                case SizeMasking.MiB4: return L.T("set.mask.4m");
                case SizeMasking.MiB16: return L.T("set.mask.16m");
                case SizeMasking.Pow2: return L.T("set.mask.pow2");
                default: return L.T("set.mask.1m");
            }
        }

        public string IterationsName(int iterations)
        {
            if (iterations >= 2400000) return L.T("set.iter.max");
            if (iterations >= 1200000) return L.T("set.iter.high");
            return L.T("set.iter.normal");
        }

        /// <summary>解析 "Ctrl+Shift+O" 这样的快捷键字符串。</summary>
        public static bool TryParseHotkey(string text, out Keys keys)
        {
            keys = Keys.None;
            if (string.IsNullOrEmpty(text)) return false;

            string[] parts = text.Split('+');
            Keys modifiers = Keys.None;
            string name = null;
            foreach (string raw in parts)
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                switch (part.ToLowerInvariant())
                {
                    case "ctrl": case "control": modifiers |= Keys.Control; break;
                    case "alt": modifiers |= Keys.Alt; break;
                    case "shift": modifiers |= Keys.Shift; break;
                    default: name = part; break;
                }
            }
            if (name == null) return false;

            try
            {
                Keys key = (Keys)Enum.Parse(typeof(Keys), name, true);
                keys = modifiers | key;
                return true;
            }
            catch { return false; }
        }

        public static string FormatHotkey(Keys keys)
        {
            if (keys == Keys.None) return string.Empty;
            var sb = new StringBuilder();
            if ((keys & Keys.Control) == Keys.Control) sb.Append("Ctrl+");
            if ((keys & Keys.Alt) == Keys.Alt) sb.Append("Alt+");
            if ((keys & Keys.Shift) == Keys.Shift) sb.Append("Shift+");
            Keys key = keys & ~(Keys.Control | Keys.Alt | Keys.Shift);
            sb.Append(key.ToString());
            return sb.ToString();
        }
    }
}
