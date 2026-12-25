// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;

namespace Lumora.Core.Assets;

// emoji that only read right as one glyph: joined with joiners (family, pride flag), flag pairs, skin tones, keycaps
// and tag flags. the emoji font joins them by shaping, we only find where one starts and how far it runs -xlinka
internal static class EmojiClusters
{
    private const char Joiner = '\u200D';
    private const char Keycap = '\u20E3';
    private const char EmojiStyle = '\uFE0F';
    private const char TextStyle = '\uFE0E';

    // none of these chars, no cluster anywhere. a joiner, the keycap mark, the high half of the plane with flags and
    // skin tones, or the tag plane's. a face on its own (another high half) never needs joining. one vector search,
    // plain text pays next to nothing for it
    private static readonly SearchValues<char> Marks = SearchValues.Create("\u200D\u20E3\uD83C\uDB40");

    public static bool MayHold(string text) => text.AsSpan().ContainsAny(Marks);

    // chars in the cluster starting at index, 0 when none starts there
    public static int LengthAt(string text, int index)
    {
        int first = CodepointAt(text, index, out int width);
        if (first < 0)
            return 0;
        int at = index + width;

        if (IsRegional(first))
        {
            int second = CodepointAt(text, at, out int next);
            return IsRegional(second) ? width + next : 0;
        }

        if (first is >= '0' and <= '9' or '#' or '*')
        {
            int k = at;
            if (k < text.Length && text[k] == EmojiStyle)
                k++;
            return k < text.Length && text[k] == Keycap ? k + 1 - index : 0;
        }

        // black flag then tag letters then the cancel tag, the england, scotland and wales flags
        if (first == 0x1F3F4 && CodepointAt(text, at, out _) is >= 0xE0020 and <= 0xE007E)
        {
            int k = at;
            while (CodepointAt(text, k, out int step) is int tag and >= 0xE0020 and <= 0xE007F)
            {
                k += step;
                if (tag == 0xE007F)
                    return k - index;
            }
            return 0;
        }

        if (!IsBase(first))
            return 0;

        bool joined = false;
        while (at < text.Length)
        {
            char c = text[at];
            if (c is EmojiStyle or TextStyle)
            {
                at++;
                continue;
            }
            int cp = CodepointAt(text, at, out int step);
            if (IsSkinTone(cp))
            {
                at += step;
                joined = true;
                continue;
            }
            if (c == Joiner && CodepointAt(text, at + 1, out int after) is int next && IsBase(next))
            {
                at += 1 + after;
                joined = true;
                continue;
            }
            break;
        }
        return joined ? at - index : 0;
    }

    private static int CodepointAt(string text, int index, out int width)
    {
        width = 0;
        if ((uint)index >= (uint)text.Length)
            return -1;
        char c = text[index];
        if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            width = 2;
            return char.ConvertToUtf32(c, text[index + 1]);
        }
        width = 1;
        return char.IsSurrogate(c) ? -1 : c;
    }

    private static bool IsRegional(int cp) => cp is >= 0x1F1E6 and <= 0x1F1FF;

    private static bool IsSkinTone(int cp) => cp is >= 0x1F3FB and <= 0x1F3FF;

    // what joins either side of a joiner: the emoji planes and the older symbol blocks that hold hearts, gender signs,
    // the medical staff and the like
    private static bool IsBase(int cp) => cp switch
    {
        >= 0x1F000 and <= 0x1FAFF => !IsSkinTone(cp) && !IsRegional(cp),
        >= 0x2600 and <= 0x27BF => true,
        >= 0x2B00 and <= 0x2BFF => true,
        >= 0x2300 and <= 0x23FF => true,
        >= 0x2190 and <= 0x21FF => true,
        0x00A9 or 0x00AE or 0x203C or 0x2049 or 0x2122 or 0x2139 or 0x24C2 or 0x2934 or 0x2935 or 0x3030 or 0x303D
            or 0x3297 or 0x3299 => true,
        >= 0x25AA and <= 0x25FE => true,
        _ => false,
    };
}
