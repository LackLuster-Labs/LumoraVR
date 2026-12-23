// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Globalization; // For StringInfo
using System.Text; // For StringBuilder

namespace Lumora.Script;

[Node("Strings/Reverse", Description = "Reverses the text while keeping complex Unicode symbols like emojis intact.",
    Keywords = "text, string, reverse")]
public sealed class TextReverse : ValueNode
{

    /// <summary> Reverses a string in a way that preserves multi-character Unicode correctly. </summary>
    private static string ReverseTextGraphemeAware(string text)
    {

        // Grapheme Clusters and Multi-character Unicode Symbols are a rabbit hole that I hope nobody will ever need
        // to actually look into further. Thankfully .NET mostly abstracts it away for us using the simple concept
        // of "Elements", so we can just use that and say "We tried our best" if some crazy weird Unicode character
        // doesn't work in the future.
        // - JanoschR

        // StringInfo allows us to get "elements" instead of raw characters
        var info = new StringInfo(text);

        var builder = new StringBuilder(text.Length);
        var count = info.LengthInTextElements;

        for (int i = 0; i < count; i++)
        {
            builder.Append(info.SubstringByTextElements((count - 1) - i, 1));
        }

        return builder.ToString();
    }


    public static string Run(string? text)
    {

        // Reversing null would crash and an empty string won't do anything
        if (string.IsNullOrEmpty(text)) return string.Empty;

        return ReverseTextGraphemeAware(text);
    }
}