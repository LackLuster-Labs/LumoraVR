// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Osc;

public static class OscAddress
{
    public const int MaxLength = 1024;

    // hostile pattern guard, past this many steps it doesn't match
    private const int MaxMatchSteps = 100_000;

    // starts with /, printable ASCII, no space, no #. pattern chars allowed, senders may use them
    public static bool IsValid(string? address)
    {
        if (string.IsNullOrEmpty(address) || address.Length > MaxLength || address[0] != '/')
            return false;
        foreach (char c in address)
        {
            if (c is <= ' ' or >= (char)0x7F or '#')
                return false;
        }
        return true;
    }

    // OSC 1.0 matching, ? one character, * any run, [a-c] and [!a-c] one of a set, {a,b} one of a list. none of them
    // crosses a slash
    public static bool Matches(string pattern, string address)
    {
        if (pattern.IndexOfAny(PatternCharacters) < 0)
            return pattern == address;
        int steps = 0;
        return Match(pattern, 0, address, 0, ref steps);
    }

    private static readonly char[] PatternCharacters = { '?', '*', '[', '{' };

    private static bool Match(string pattern, int p, string text, int t, ref int steps)
    {
        while (p < pattern.Length)
        {
            if (++steps > MaxMatchSteps)
                return false;
            char c = pattern[p];
            switch (c)
            {
                case '*':
                    for (int skip = t; ; skip++)
                    {
                        if (Match(pattern, p + 1, text, skip, ref steps))
                            return true;
                        if (skip >= text.Length || text[skip] == '/' || steps > MaxMatchSteps)
                            return false;
                    }
                case '?':
                    if (t >= text.Length || text[t] == '/')
                        return false;
                    p++;
                    t++;
                    continue;
                case '[':
                    if (t >= text.Length || text[t] == '/' || !InSet(pattern, ref p, text[t]))
                        return false;
                    t++;
                    continue;
                case '{':
                    return MatchList(pattern, p, text, t, ref steps);
                default:
                    if (t >= text.Length || text[t] != c)
                        return false;
                    p++;
                    t++;
                    continue;
            }
        }
        return t == text.Length;
    }

    // p starts on the [ and ends just past the ]. a set with no ] matches nothing
    private static bool InSet(string pattern, ref int p, char c)
    {
        int end = pattern.IndexOf(']', p + 1);
        if (end < 0)
            return false;
        int at = p + 1;
        bool negate = at < end && pattern[at] == '!';
        if (negate)
            at++;
        bool found = false;
        for (; at < end; at++)
        {
            if (at + 2 < end && pattern[at + 1] == '-')
            {
                found |= c >= pattern[at] && c <= pattern[at + 2];
                at += 2;
            }
            else
                found |= c == pattern[at];
        }
        p = end + 1;
        return found != negate;
    }

    private static bool MatchList(string pattern, int p, string text, int t, ref int steps)
    {
        int end = pattern.IndexOf('}', p + 1);
        if (end < 0)
            return false;
        int start = p + 1;
        while (start <= end)
        {
            int comma = pattern.IndexOf(',', start, end - start);
            int stop = comma < 0 ? end : comma;
            int length = stop - start;
            if (t + length <= text.Length && string.CompareOrdinal(pattern, start, text, t, length) == 0
                && Match(pattern, end + 1, text, t + length, ref steps))
                return true;
            start = stop + 1;
        }
        return false;
    }
}
