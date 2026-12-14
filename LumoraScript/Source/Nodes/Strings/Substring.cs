// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

[Node("Strings/Substring", Description = "Length characters from start; the part of that range outside the text is left out, so a start of -2 with a length of 3 is the first character alone. Left alone, length takes the rest of the text.",
    Keywords = "slice, part, cut, mid, left, right")]
public sealed class Substring : ValueNode
{
    public static string Run(string? text, int start, int length = int.MaxValue)
    {
        text ??= string.Empty;
        long end = Math.Min((long)start + Math.Max(length, 0), text.Length);
        int from = Math.Clamp(start, 0, text.Length);
        return text.Substring(from, (int)Math.Max(end - from, 0L));
    }
}
