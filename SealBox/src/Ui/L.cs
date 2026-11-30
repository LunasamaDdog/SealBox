using System;
using System.Collections.Generic;

namespace SealBox.Ui
{
    internal enum Lang
    {
        ZhCN = 0,
        ZhTW = 1,
        En = 2,
        Ja = 3
    }

    /// <summary>界面文案引擎。缺键时原样返回键名，便于早期发现漏翻。</summary>
    internal static class L
    {
        private static Dictionary<string, string> _map = LangData.Get(Lang.ZhCN);

        public static Lang Current { get; private set; }

        public static void Set(Lang lang)
        {
            Current = lang;
            _map = LangData.Get(lang);
        }

        public static string T(string key)
        {
            if (key == null) return string.Empty;
            string value;
            return _map.TryGetValue(key, out value) ? value : key;
        }

        public static string F(string key, params object[] args)
        {
            string pattern = T(key);
            try { return string.Format(pattern, args); }
            catch { return pattern; }
        }

        public static string Code(Lang lang)
        {
            switch (lang)
            {
                case Lang.ZhTW: return "zh-TW";
                case Lang.En: return "en-US";
                case Lang.Ja: return "ja-JP";
                default: return "zh-CN";
            }
        }

        public static Lang Parse(string code)
        {
            if (string.IsNullOrEmpty(code)) return Lang.ZhCN;
            switch (code.Trim().ToLowerInvariant())
            {
                case "zh-tw":
                case "zh-hant":
                case "tw": return Lang.ZhTW;
                case "en":
                case "en-us":
                case "en-gb": return Lang.En;
                case "ja":
                case "ja-jp":
                case "jp": return Lang.Ja;
                default: return Lang.ZhCN;
            }
        }

        /// <summary>语言在下拉框里显示的名字（始终用该语言自己的写法）。</summary>
        public static string Display(Lang lang)
        {
            switch (lang)
            {
                case Lang.ZhTW: return "繁體中文";
                case Lang.En: return "English";
                case Lang.Ja: return "日本語";
                default: return "简体中文";
            }
        }

        public static readonly Lang[] All = { Lang.ZhCN, Lang.ZhTW, Lang.En, Lang.Ja };

        /// <summary>自检用：不同语言之间的键差异（四套字典逐键对比）。</summary>
        public static string CheckConsistency()
        {
            var reference = LangData.Get(Lang.ZhCN);
            var problems = new List<string>();
            foreach (Lang lang in All)
            {
                if (lang == Lang.ZhCN) continue;
                Dictionary<string, string> map = LangData.Get(lang);
                foreach (string key in reference.Keys)
                {
                    if (!map.ContainsKey(key)) problems.Add(Code(lang) + " missing " + key);
                }
                foreach (string key in map.Keys)
                {
                    if (!reference.ContainsKey(key)) problems.Add(Code(lang) + " extra " + key);
                }
            }
            return problems.Count == 0 ? null : string.Join("; ", problems.ToArray());
        }

        public static int KeyCount
        {
            get { return LangData.Get(Lang.ZhCN).Count; }
        }
    }
}
