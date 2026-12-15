// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Godot.Hooks;

internal enum FontScript { Other, Cjk, Hangul, Thai, Indic, Emoji }

// which regions shapes to use, the same han character is drawn differently in each
internal enum HanForm { Unknown, Japanese, Korean, Simplified, Traditional, HongKong }

internal sealed record FontFace(string Path, int Index, string Family, int Weight, int Width, bool Italic, bool Mono, uint CodePages);

// the os font system, nothing it says is trusted past the file being there
internal interface IFontSource
{
    // the file of a family by its exact name, null when it isn't installed
    string? PathOf(string family);

    // paths the os would pick for the text, dont trust the order
    IEnumerable<string> Matches(string family, string text, string locale);

    // one file per installed family, any order and repeats are fine. only called when the lookups before it found nothing good
    IEnumerable<string> All();

    // files next to this one with the other weights of the family
    IEnumerable<string> Siblings(string path);

    // the faces with outlines in a file, empty when it can't be read
    IReadOnlyList<FontFace> Faces(string path);

    bool Covers(FontFace face, int codepoint);
}

// for characters the games own fonts lack. font systems only answer best guess first on some machines, others put a
// latin font ahead of the japanese one, bloody useless. so every answer is only a candidate, it has to have the
// character and then the ranking below decides, no list order gets in - xlinka
internal static class FontPicker
{
    private const int Regular = 400;
    private const int NormalWidth = 5;

    public static HanForm FormOf(string? locale)
    {
        if (string.IsNullOrEmpty(locale))
            return HanForm.Japanese;
        if (locale.StartsWith("ko", StringComparison.OrdinalIgnoreCase))
            return HanForm.Korean;
        // japanese for every other language, avatars and people carry japanese names way more often than chinese ones
        if (!locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            return HanForm.Japanese;
        if (Tagged(locale, "HK") || Tagged(locale, "MO"))
            return HanForm.HongKong;
        return Tagged(locale, "TW") || Tagged(locale, "Hant") ? HanForm.Traditional : HanForm.Simplified;
    }

    private static bool Tagged(string locale, string tag)
    {
        foreach (var part in locale.Split('-', '_', '.', '@'))
            if (part.Equals(tag, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static string LocaleOf(FontScript script, HanForm form) => script switch
    {
        FontScript.Hangul => "ko",
        FontScript.Thai => "th",
        FontScript.Cjk => form switch
        {
            HanForm.Korean => "ko",
            HanForm.Simplified => "zh-CN",
            HanForm.Traditional => "zh-TW",
            HanForm.HongKong => "zh-HK",
            _ => "ja",
        },
        _ => "",
    };

    // null when nothing on the machine has the character
    public static FontFace? Pick(int codepoint, FontScript script, HanForm form, IFontSource source)
    {
        if (script == FontScript.Hangul)
            form = HanForm.Korean;
        var known = Families(script, form);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ranked = new List<(FontFace Face, Rank Rank)>();

        void Consider(string? path)
        {
            if (string.IsNullOrEmpty(path) || !seen.Add(path))
                return;
            foreach (var face in source.Faces(path))
                // a colour font's plain outlines are often empty, it would draw nothing
                if (!Says(face, "Color") && source.Covers(face, codepoint))
                    ranked.Add((face, RankOf(face, script, form, known, source)));
        }

        FontFace? Chosen()
        {
            if (Best(ranked) is not { } best)
                return null;
            // asked for regular and handed a black or a hairline, its neighbours on disk may have the right one
            if (best.Rank.Weight > 100)
            {
                foreach (var path in source.Siblings(best.Face.Path))
                    Consider(path);
                best = Best(ranked) ?? best;
            }
            return best.Face;
        }

        foreach (var family in known)
            Consider(source.PathOf(family));
        if (Best(ranked) is { Rank.Listed: < int.MaxValue })
            return Chosen();

        string text = char.ConvertFromUtf32(codepoint);
        string locale = LocaleOf(script, form);
        foreach (var path in source.Matches(known.Length > 0 ? known[0] : "sans-serif", text, locale))
            Consider(path);
        foreach (var path in source.Matches("sans-serif", text, locale))
            Consider(path);

        // the system's guess is good enough once it has the script's whole alphabet in the right shapes, otherwise
        // every installed family gets a look
        if (Best(ranked) is not { Rank: { Partial: false, Form: 0 } })
            foreach (var path in source.All())
                Consider(path);
        return Chosen();
    }

    private static (FontFace Face, Rank Rank)? Best(List<(FontFace Face, Rank Rank)> ranked)
    {
        (FontFace Face, Rank Rank)? best = null;
        foreach (var candidate in ranked)
            if (best is not { } held || candidate.Rank.CompareTo(held.Rank) < 0)
                best = candidate;
        return best;
    }

    // smaller is better, compared top to bottom. names and paths come last so two machines with the same fonts agree
    // whatever order they list them in
    internal readonly record struct Rank(bool Partial, int Form, int Listed, int Kind, int Weight, int Shape, string Family, string Path, int Index)
        : IComparable<Rank>
    {
        public int CompareTo(Rank other)
        {
            int c = Partial.CompareTo(other.Partial);
            if (c == 0) c = Form.CompareTo(other.Form);
            if (c == 0) c = Listed.CompareTo(other.Listed);
            if (c == 0) c = Kind.CompareTo(other.Kind);
            if (c == 0) c = Weight.CompareTo(other.Weight);
            if (c == 0) c = Shape.CompareTo(other.Shape);
            if (c == 0) c = string.CompareOrdinal(Family, other.Family);
            if (c == 0) c = string.CompareOrdinal(Path, other.Path);
            return c != 0 ? c : Index.CompareTo(other.Index);
        }
    }

    private static Rank RankOf(FontFace face, FontScript script, HanForm form, string[] known, IFontSource source)
    {
        bool partial = false;
        foreach (int letter in Alphabet(script, form))
            partial |= !source.Covers(face, letter);
        int listed = Array.FindIndex(known, name => name.Equals(face.Family, StringComparison.OrdinalIgnoreCase));
        return new Rank(partial, script is FontScript.Cjk or FontScript.Hangul ? FormRank(FormsOf(face), form) : 0,
            listed < 0 ? int.MaxValue : listed, KindOf(face), System.Math.Abs(face.Weight - Regular),
            System.Math.Abs(face.Width - NormalWidth) + (face.Italic ? 10 : 0), face.Family, face.Path, face.Index);
    }

    // a letter or two every real font of the script has, so one that only carries its punctuation doesn't win
    private static int[] Alphabet(FontScript script, HanForm form) => script switch
    {
        FontScript.Cjk => form switch
        {
            HanForm.Simplified => new[] { 0x7684, 0x8FD9 },
            HanForm.Traditional or HanForm.HongKong => new[] { 0x7684, 0x9019 },
            HanForm.Korean => new[] { 0xD55C, 0x65E5 },
            _ => new[] { 0x3042, 0x65E5 },
        },
        FontScript.Hangul => new[] { 0xD55C, 0xAD6D },
        FontScript.Thai => new[] { 0x0E01 },
        _ => Array.Empty<int>(),
    };

    // the wanted shapes first, then the closest region, a font that doesnt say comes last
    private static int FormRank(List<HanForm> has, HanForm want)
    {
        var order = want switch
        {
            HanForm.Korean => new[] { HanForm.Korean, HanForm.Japanese, HanForm.Traditional, HanForm.HongKong, HanForm.Simplified },
            HanForm.Simplified => new[] { HanForm.Simplified, HanForm.HongKong, HanForm.Traditional, HanForm.Japanese, HanForm.Korean },
            HanForm.Traditional => new[] { HanForm.Traditional, HanForm.HongKong, HanForm.Japanese, HanForm.Korean, HanForm.Simplified },
            HanForm.HongKong => new[] { HanForm.HongKong, HanForm.Traditional, HanForm.Japanese, HanForm.Korean, HanForm.Simplified },
            _ => new[] { HanForm.Japanese, HanForm.Traditional, HanForm.HongKong, HanForm.Korean, HanForm.Simplified },
        };
        for (int i = 0; i < order.Length; i++)
            if (has.Contains(order[i]))
                return i;
        return order.Length;
    }

    // go by the family name first. the code page bits are the fonts own claim and some claim every bloody one of them - xlinka
    internal static List<HanForm> FormsOf(FontFace face)
    {
        var forms = new List<HanForm>();
        foreach (var word in face.Family.Split(' ', '-', '_'))
        {
            HanForm named = word.ToUpperInvariant() switch
            {
                "JP" or "JA" or "J" => HanForm.Japanese,
                "KR" or "KO" or "K" => HanForm.Korean,
                "SC" or "CN" or "GB" => HanForm.Simplified,
                "TC" or "TW" => HanForm.Traditional,
                "HK" or "HC" => HanForm.HongKong,
                _ => HanForm.Unknown,
            };
            if (named != HanForm.Unknown)
            {
                forms.Add(named);
                return forms;
            }
        }
        foreach (var (form, families) in Regional)
            if (Array.Exists(families, name => name.Equals(face.Family, StringComparison.OrdinalIgnoreCase)))
                forms.Add(form);
        if (forms.Count > 0)
            return forms;
        bool japanese = (face.CodePages & (1u << 17)) != 0, simplified = (face.CodePages & (1u << 18)) != 0;
        bool korean = (face.CodePages & (1u << 19 | 1u << 21)) != 0, traditional = (face.CodePages & (1u << 20)) != 0;
        if (japanese && simplified && korean && traditional)
            return forms;
        if (japanese) forms.Add(HanForm.Japanese);
        if (simplified) forms.Add(HanForm.Simplified);
        if (korean) forms.Add(HanForm.Korean);
        if (traditional) forms.Add(HanForm.Traditional);
        return forms;
    }

    // sans first, then serif, then fixed width, since it ends up next to a sans on a panel
    private static int KindOf(FontFace face)
    {
        if (face.Mono || Says(face, "Mono") || Says(face, "Code"))
            return 2;
        foreach (var serif in Serifs)
            if (Says(face, serif))
                return 1;
        return 0;
    }

    private static bool Says(FontFace face, string word) => face.Family.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static readonly string[] Serifs = { "Serif", "Mincho", "Ming", "Song", "Batang", "Myeongjo", "Myungjo", "Sung", "SimSun", "Kai" };

    // best first. system fonts of the desktops come before what people install, each only counts where it exists
    private static readonly (HanForm Form, string[] Families)[] Regional =
    {
        (HanForm.Japanese, new[]
        {
            "Yu Gothic UI", "Yu Gothic", "Meiryo UI", "Meiryo", "Hiragino Sans", "Hiragino Kaku Gothic ProN", "Noto Sans CJK JP",
            "Source Han Sans", "Source Han Sans JP", "Noto Sans JP", "BIZ UDPGothic", "BIZ UDGothic", "IPAexGothic", "IPAPGothic",
            "IPAGothic", "VL PGothic", "VL Gothic", "TakaoPGothic", "TakaoGothic", "M PLUS 1p", "M PLUS 1", "Sazanami Gothic",
            "MS PGothic", "MS UI Gothic", "MS Gothic",
        }),
        (HanForm.Korean, new[]
        {
            "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Source Han Sans K", "Source Han Sans KR", "Noto Sans KR",
            "NanumGothic", "NanumBarunGothic", "Pretendard", "Baekmuk Gulim", "UnDotum", "Gulim", "Dotum",
        }),
        (HanForm.Simplified, new[]
        {
            "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Source Han Sans CN", "Source Han Sans SC",
            "Noto Sans SC", "Hiragino Sans GB", "WenQuanYi Micro Hei", "WenQuanYi Zen Hei", "Sarasa Gothic SC", "Droid Sans Fallback",
            "SimHei", "SimSun",
        }),
        (HanForm.Traditional, new[]
        {
            "Microsoft JhengHei UI", "Microsoft JhengHei", "PingFang TC", "Noto Sans CJK TC", "Source Han Sans TW", "Source Han Sans TC",
            "Noto Sans TC", "Sarasa Gothic TC", "AR PL UMing TW", "PMingLiU", "MingLiU",
        }),
        (HanForm.HongKong, new[]
        {
            "PingFang HK", "Noto Sans CJK HK", "Source Han Sans HK", "Source Han Sans HC", "Noto Sans HK", "AR PL UMing HK",
        }),
    };

    private static readonly string[] Thai = { "Leelawadee UI", "Thonburi", "Noto Sans Thai UI", "Noto Sans Thai", "Garuda", "Loma", "Waree", "Norasi" };
    private static readonly string[] Emoji = { "Segoe UI Emoji", "Noto Emoji", "Segoe UI Symbol", "Noto Sans Symbols 2", "Noto Sans Symbols2", "Noto Sans Symbols", "Symbola", "DejaVu Sans" };
    private static readonly string[] Indic = { "Nirmala UI" };
    private static readonly string[] Other = { "Segoe UI", "Helvetica Neue", "Noto Sans", "DejaVu Sans", "Segoe UI Symbol", "Noto Sans Symbols 2", "Noto Sans Math" };

    private static string[] Families(FontScript script, HanForm form) => script switch
    {
        FontScript.Cjk or FontScript.Hangul => Array.Find(Regional, r => r.Form == form).Families ?? Array.Empty<string>(),
        FontScript.Thai => Thai,
        FontScript.Emoji => Emoji,
        FontScript.Indic => Indic,
        _ => Other,
    };

    public static FontScript ScriptOf(int cp) => cp switch
    {
        >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F or >= 0xA960 and <= 0xA97F
            or >= 0xAC00 and <= 0xD7FF => FontScript.Hangul,
        >= 0x2E80 and <= 0x2FDF or >= 0x3000 and <= 0x312F or >= 0x3190 and <= 0x33FF or >= 0x3400 and <= 0x4DBF
            or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE4F
            or >= 0xFF00 and <= 0xFFEF or >= 0x1AFF0 and <= 0x1B16F or >= 0x20000 and <= 0x3FFFF => FontScript.Cjk,
        >= 0x0E00 and <= 0x0EFF => FontScript.Thai,
        >= 0x0900 and <= 0x0DFF => FontScript.Indic,
        >= 0x2600 and <= 0x27BF or >= 0x1F000 and <= 0x1FAFF => FontScript.Emoji,
        _ => FontScript.Other,
    };
}
