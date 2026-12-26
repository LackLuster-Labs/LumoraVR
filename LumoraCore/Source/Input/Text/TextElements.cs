// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Globalization;

namespace Lumora.Core.Input;

// carets and deletes stop between displayed characters, emoji and combining marks included
internal static class TextElements
{
    public static int Previous(string text, int caret)
    {
        int previous = 0;
        foreach (int boundary in StringInfo.ParseCombiningCharacters(text))
        {
            if (boundary >= caret) break;
            previous = boundary;
        }
        return previous;
    }

    public static int Next(string text, int caret)
    {
        foreach (int boundary in StringInfo.ParseCombiningCharacters(text))
            if (boundary > caret) return boundary;
        return text.Length;
    }

    public static int Floor(string text, int caret)
        => caret >= text.Length ? text.Length : Previous(text, caret + 1);

    public static string RemoveLast(string text) => text[..Previous(text, text.Length)];

    // ctrl + backspace at the end, same word rule as the text fields: letters, digits and underscores
    public static string RemoveLastWord(string text)
    {
        int i = text.Length;
        while (i > 0 && !IsWordChar(text[i - 1])) i--;
        while (i > 0 && IsWordChar(text[i - 1])) i--;
        return text[..Floor(text, i)];
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    // a name's first shown character, a whole emoji or accented letter, never half a surrogate pair. that half
    // took down the canvas drawing it - xlinka
    public static string First(string text)
        => string.IsNullOrEmpty(text) ? string.Empty : StringInfo.GetNextTextElement(text, 0);

    // at most max chars ending on a character boundary
    public static string Cut(string text, int max)
        => max <= 0 ? string.Empty : text.Length <= max ? text : text[..Floor(text, max)];
}
