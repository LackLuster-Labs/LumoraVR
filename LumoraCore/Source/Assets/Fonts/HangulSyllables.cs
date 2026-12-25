// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// decomposed korean (conjoining jamo, what nfd text hands over) only joins up through font shaping and we draw per
// codepoint, so the jamo become the syllable they spell and the ones folded in turn into zero width spaces. every
// index stays put, same trick as ArabicForms -xlinka
internal static class HangulSyllables
{
    private const char Hidden = '\u200B';
    private const int SBase = 0xAC00;
    private const int LBase = 0x1100;
    private const int VBase = 0x1161;
    private const int TBase = 0x11A7;
    private const int LCount = 19;
    private const int VCount = 21;
    private const int TCount = 28;
    private const int SCount = LCount * VCount * TCount;

    public static string Compose(string text)
    {
        if (string.IsNullOrEmpty(text) || !HasJoiningJamo(text))
            return text;

        char[]? chars = null;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            int l = c - LBase;
            if ((uint)l < LCount && i + 1 < text.Length && (uint)(text[i + 1] - VBase) < VCount)
            {
                int v = text[i + 1] - VBase;
                int t = i + 2 < text.Length && IsTrailing(text[i + 2]) ? text[i + 2] - TBase : 0;
                chars ??= text.ToCharArray();
                chars[i] = (char)(SBase + (l * VCount + v) * TCount + t);
                chars[i + 1] = Hidden;
                if (t != 0)
                    chars[i + 2] = Hidden;
                i += t != 0 ? 3 : 2;
                continue;
            }

            // a syllable with no final takes a trailing jamo after it, nfc does the same
            int s = c - SBase;
            if ((uint)s < SCount && s % TCount == 0 && i + 1 < text.Length && IsTrailing(text[i + 1]))
            {
                chars ??= text.ToCharArray();
                chars[i] = (char)(c + (text[i + 1] - TBase));
                chars[i + 1] = Hidden;
                i += 2;
                continue;
            }
            i++;
        }
        return chars == null ? text : new string(chars);
    }

    private static bool IsTrailing(char c) => (uint)(c - TBase - 1) < TCount - 1;

    // a vowel or final jamo past the first char, nothing composes without one
    private static bool HasJoiningJamo(string text)
    {
        for (int i = 1; i < text.Length; i++)
        {
            if (text[i] is >= '\u1161' and <= '\u11C2')
                return true;
        }
        return false;
    }
}
