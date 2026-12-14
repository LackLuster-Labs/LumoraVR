// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// a null item reads as empty text. chars with no separator give back the text they spell, surrogate pairs and all -xlinka
[Node("Strings/Collections/Join List", Description = "The list's items as one text, end to end with separator between each two. A list of characters with no separator gives back the text they spell.",
    Keywords = "implode, concatenate, glue, string, join characters")]
[FormerName("CharactersToText", Signature = "list<char>,string")]
public sealed class JoinList : ReadNode
{
    [return: Port("text")]
    public static string Run(ScriptList<string>? list, string? separator)
    {
        if (list == null || list.Count == 0)
            return string.Empty;
        return string.Join(separator ?? string.Empty, list.Items);
    }

    [return: Port("text")]
    public static string Run(ScriptList<char>? characters, string? separator)
    {
        if (characters == null || characters.Count == 0)
            return string.Empty;
        if (!string.IsNullOrEmpty(separator))
            return string.Join(separator, characters.Items);
        return string.Create(characters.Count, characters.Items, static (span, items) =>
        {
            for (int i = 0; i < span.Length; i++)
                span[i] = items[i];
        });
    }
}
