using System;
using System.Text;
using UnityEngine;

namespace UpsideDownFishing
{
    public enum Language { English, Chinese }

    /// <summary>
    /// Tiny localization layer: the current language (persisted in PlayerPrefs, first run follows the
    /// system language), inline string pairs via <see cref="T"/>, the matching font, and a word wrap
    /// that also breaks CJK text (TextMesh has no wrapping of its own).
    ///
    /// Fonts: Fredoka SemiBold for English; Noto Sans SC SemiBold (SIL OFL, subset to ASCII + GB2312,
    /// see Resources/Fonts/NotoSansSC-OFL.txt) for Chinese, since Fredoka has no CJK glyphs.
    /// </summary>
    public static class Loc
    {
        const string PrefKey = "udf.language";

        static bool s_Loaded;
        static Language s_Current;
        static Font s_Latin, s_Cjk;

        /// <summary>Raised after <see cref="Set"/> changes the language.</summary>
        public static event Action Changed;

        public static Language Current { get { Load(); return s_Current; } }
        public static bool IsChinese => Current == Language.Chinese;

        /// <summary>Picks the string for the current language.</summary>
        public static string T(string en, string zh) => IsChinese && !string.IsNullOrEmpty(zh) ? zh : en;

        public static void Set(Language lang)
        {
            Load();
            try { PlayerPrefs.SetInt(PrefKey, (int)lang); PlayerPrefs.Save(); } catch { }
            if (lang == s_Current) return;
            s_Current = lang;
            Changed?.Invoke();
        }

        static void Load()
        {
            if (s_Loaded) return;
            s_Loaded = true;
            int saved = -1;
            try { saved = PlayerPrefs.GetInt(PrefKey, -1); } catch { }
            if (saved >= 0 && saved <= (int)Language.Chinese) s_Current = (Language)saved;
            else
            {
                var sys = Application.systemLanguage;
                s_Current = sys == SystemLanguage.Chinese || sys == SystemLanguage.ChineseSimplified || sys == SystemLanguage.ChineseTraditional
                    ? Language.Chinese : Language.English;
            }
        }

        // ------------------------------------------------------------------ fonts

        /// <summary>The font for the current language.</summary>
        public static Font Font => FontFor(Current);

        public static Font FontFor(Language lang)
        {
            if (lang == Language.Chinese)
            {
                if (s_Cjk == null) s_Cjk = Resources.Load<Font>("Fonts/NotoSansSC-SemiBold");
                if (s_Cjk != null) return s_Cjk;
                Debug.LogWarning("[UDF] Chinese font missing, falling back to the Latin font.");
            }
            if (s_Latin == null) s_Latin = Resources.Load<Font>("Fonts/Fredoka-SemiBold");
            if (s_Latin == null) s_Latin = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return s_Latin;
        }

        // ------------------------------------------------------------------ wrapping

        /// <summary>
        /// Word-wraps plain text at about <paramref name="width"/> Latin characters. A CJK character
        /// counts as two and may break anywhere (except before closing punctuation); runs of Latin
        /// letters / digits stay together.
        /// </summary>
        public static string Wrap(string text, int width)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= width / 2) return text;
            var sb = new StringBuilder(text.Length + 8);
            var paras = text.Split('\n');
            for (int p = 0; p < paras.Length; p++)
            {
                if (p > 0) sb.Append('\n');
                string para = paras[p];
                int col = 0, i = 0;
                while (i < para.Length)
                {
                    char c = para[i];
                    if (c == ' ')
                    {
                        // a space is dropped at a line break, kept otherwise
                        if (col > 0 && col < width) { sb.Append(' '); col++; }
                        i++;
                        continue;
                    }
                    // next token: one wide character, or a run of narrow non-space characters
                    int start = i, tokW;
                    if (IsWide(c)) { i++; tokW = 2; }
                    else
                    {
                        while (i < para.Length && para[i] != ' ' && !IsWide(para[i])) i++;
                        tokW = i - start;
                    }
                    bool noBreak = IsNoLineStart(c);
                    if (col > 0 && col + tokW > width && !noBreak)
                    {
                        // trim a trailing space before breaking
                        if (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
                        sb.Append('\n');
                        col = 0;
                    }
                    sb.Append(para, start, i - start);
                    col += tokW;
                }
            }
            return sb.ToString();
        }

        static bool IsWide(char c) =>
            (c >= 0x2E80 && c <= 0x9FFF) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFF60) || (c >= 0x3000 && c <= 0x303F);

        static bool IsNoLineStart(char c) => "，。！？、；：）」』》】…—,.!?;:)".IndexOf(c) >= 0;
    }
}
