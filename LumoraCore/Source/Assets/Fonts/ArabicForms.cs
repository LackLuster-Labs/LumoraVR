// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// substitute presentation forms, dont fuck with character indices
// Arabic and Persian only and combining marks stay with the preceding letter - xlinka
internal static class ArabicForms
{
    private const char Hidden = '​';

    public static string Shape(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        bool any = false;
        foreach (char c in text)
        {
            if (c >= 0x0621 && c <= 0x06D3)
            {
                any = true;
                break;
            }
        }
        if (!any)
            return text;

        var chars = text.ToCharArray();
        for (int i = 0; i < text.Length; i++)
        {
            if (chars[i] != text[i])
                continue;
            int alone = Alone(text[i], out bool dual);
            if (alone == 0)
                continue;
            bool before = JoinsOnward(text, Previous(text, i));
            int next = Next(text, i);
            int ligature = text[i] == 'ل' && next >= 0 ? LamAlef(text[next]) : 0;
            if (ligature > 0)
            {
                chars[i] = (char)(ligature + (before ? 1 : 0));
                chars[next] = Hidden;
                continue;
            }
            bool after = dual && JoinsBack(text, next);
            chars[i] = (char)(alone + (before && after ? 3 : before ? 1 : after ? 2 : 0));
        }
        return new string(chars);
    }

    private static int Previous(string text, int i)
    {
        for (int k = i - 1; k >= 0; k--)
            if (!Transparent(text[k]))
                return k;
        return -1;
    }

    private static int Next(string text, int i)
    {
        for (int k = i + 1; k < text.Length; k++)
            if (!Transparent(text[k]))
                return k;
        return -1;
    }

    private static bool Transparent(char c) => c is >= 'ً' and <= 'ٟ' or 'ٰ' or >= 'ۖ' and <= 'ۭ';

    // for the letter before, true if it joins forward onto this one
    private static bool JoinsOnward(string text, int at)
    {
        if (at < 0)
            return false;
        char c = text[at];
        return c is 'ـ' or '‍' || (Alone(c, out bool dual) != 0 && dual);
    }

    // for the letter after, true if it joins back onto this one
    private static bool JoinsBack(string text, int at)
    {
        if (at < 0)
            return false;
        char c = text[at];
        return c is 'ـ' or '‍' || (c != 'ء' && Alone(c, out _) != 0);
    }

    private static int LamAlef(char c) => c switch
    {
        'آ' => 0xFEF5,
        'أ' => 0xFEF7,
        'إ' => 0xFEF9,
        'ا' => 0xFEFB,
        _ => 0,
    };

    // the alone form, finals follow it, then initial and medial for a letter that joins on both sides
    private static int Alone(char c, out bool dual)
    {
        dual = true;
        switch (c)
        {
            case 'ء': dual = false; return 0xFE80;
            case 'آ': dual = false; return 0xFE81;
            case 'أ': dual = false; return 0xFE83;
            case 'ؤ': dual = false; return 0xFE85;
            case 'إ': dual = false; return 0xFE87;
            case 'ئ': return 0xFE89;
            case 'ا': dual = false; return 0xFE8D;
            case 'ب': return 0xFE8F;
            case 'ة': dual = false; return 0xFE93;
            case 'ت': return 0xFE95;
            case 'ث': return 0xFE99;
            case 'ج': return 0xFE9D;
            case 'ح': return 0xFEA1;
            case 'خ': return 0xFEA5;
            case 'د': dual = false; return 0xFEA9;
            case 'ذ': dual = false; return 0xFEAB;
            case 'ر': dual = false; return 0xFEAD;
            case 'ز': dual = false; return 0xFEAF;
            case 'س': return 0xFEB1;
            case 'ش': return 0xFEB5;
            case 'ص': return 0xFEB9;
            case 'ض': return 0xFEBD;
            case 'ط': return 0xFEC1;
            case 'ظ': return 0xFEC5;
            case 'ع': return 0xFEC9;
            case 'غ': return 0xFECD;
            case 'ف': return 0xFED1;
            case 'ق': return 0xFED5;
            case 'ك': return 0xFED9;
            case 'ل': return 0xFEDD;
            case 'م': return 0xFEE1;
            case 'ن': return 0xFEE5;
            case 'ه': return 0xFEE9;
            case 'و': dual = false; return 0xFEED;
            case 'ى': dual = false; return 0xFEEF;
            case 'ي': return 0xFEF1;
            case 'پ': return 0xFB56;
            case 'چ': return 0xFB7A;
            case 'ژ': dual = false; return 0xFB8A;
            case 'ک': return 0xFB8E;
            case 'گ': return 0xFB92;
            case 'ی': return 0xFBFC;
            default: dual = false; return 0;
        }
    }
}
