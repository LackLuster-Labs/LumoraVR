// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Text;

namespace Lumora.Core.Localization;

public static class PseudoLocale
{
    public const string Code = "qps-ploc";

    // ~30% longer, about what European translations of English UI text run to
    private const float PadRatio = 0.3f;
    private const string Prefix = "[!! ";
    private const string Suffix = " !!]";

    public static string Transform(string? source)
    {
        if (string.IsNullOrEmpty(source))
            return source ?? string.Empty;

        var builder = new StringBuilder(source.Length + Prefix.Length + Suffix.Length + 8);
        builder.Append(Prefix);

        // even depth is text, odd depth is a placeholder's own words like plural one other, so a plural line still
        // picks its branch. # in a branch is the count
        int depth = 0;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (c == '{' || c == '}')
            {
                if (depth == 0 && i + 1 < source.Length && source[i + 1] == c)
                {
                    builder.Append(c).Append(c);
                    i++;
                    continue;
                }
                if (c == '{')
                    depth++;
                else if (depth > 0)
                    depth--;
                builder.Append(c);
                continue;
            }
            bool syntax = (depth & 1) == 1 || (c == '#' && depth > 0);
            builder.Append(syntax ? c : Accent(c));
        }

        int pad = (int)(source.Length * PadRatio);
        if (pad > 0)
        {
            builder.Append(' ');
            builder.Append('~', pad);
        }
        builder.Append(Suffix);
        return builder.ToString();
    }

    private static char Accent(char c) => c switch
    {
        'a' => 'à',
        'b' => 'ƀ',
        'c' => 'ç',
        'd' => 'ð',
        'e' => 'é',
        'f' => 'ƒ',
        'g' => 'ğ',
        'h' => 'ĥ',
        'i' => 'í',
        'j' => 'ĵ',
        'k' => 'ķ',
        'l' => 'ļ',
        'm' => 'ɱ',
        'n' => 'ñ',
        'o' => 'ö',
        'p' => 'þ',
        'q' => 'ɋ',
        'r' => 'ŕ',
        's' => 'š',
        't' => 'ţ',
        'u' => 'ü',
        'v' => 'ṽ',
        'w' => 'ŵ',
        'x' => 'ẋ',
        'y' => 'ý',
        'z' => 'ž',
        'A' => 'À',
        'B' => 'Ɓ',
        'C' => 'Ç',
        'D' => 'Ð',
        'E' => 'É',
        'F' => 'Ƒ',
        'G' => 'Ğ',
        'H' => 'Ĥ',
        'I' => 'Í',
        'J' => 'Ĵ',
        'K' => 'Ķ',
        'L' => 'Ļ',
        'M' => 'Ṁ',
        'N' => 'Ñ',
        'O' => 'Ö',
        'P' => 'Þ',
        'Q' => 'Ɋ',
        'R' => 'Ŕ',
        'S' => 'Ŝ',
        'T' => 'Ţ',
        'U' => 'Ü',
        'V' => 'Ṽ',
        'W' => 'Ŵ',
        'X' => 'Ẋ',
        'Y' => 'Ý',
        'Z' => 'Ž',
        _ => c,
    };
}
