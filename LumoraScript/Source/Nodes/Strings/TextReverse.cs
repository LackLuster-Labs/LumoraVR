using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Lumora.Script;

[Node("Strings/Reverse", Description = "Reverse the text",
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

        // Reversing an empty string won't do anything, so we can just skip it
        if (text == null) return string.Empty;

        return ReverseTextGraphemeAware(text);
    }
}