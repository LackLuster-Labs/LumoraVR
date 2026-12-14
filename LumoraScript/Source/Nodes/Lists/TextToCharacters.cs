// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// surrogate pairs come out as both chars, Join List joins them back -xlinka
[Node("Strings/Collections/Text To Characters", Description = "Every char of text in order.",
    Keywords = "chars, string to chars, explode")]
public sealed class TextToCharacters : ReadNode
{
    [return: Port("characters")]
    public static ScriptList<char> Run(ScriptContextBase ctx, string? text)
    {
        var characters = new ScriptList<char>(ctx.Collections);
        foreach (char c in text ?? string.Empty)
            characters.Add(c);
        return characters;
    }
}
