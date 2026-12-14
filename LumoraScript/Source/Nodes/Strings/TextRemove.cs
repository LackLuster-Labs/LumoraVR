// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

[Node("Strings/Remove", Description = "Text with count characters taken out from start; the part of that range outside the text is left out, so a start of -2 with a count of 3 takes the first character alone. Left alone, count takes out everything from start on.",
    Keywords = "delete, erase, cut out")]
public sealed class TextRemove : ValueNode
{
    public static string Run(string? text, int start, int count = int.MaxValue)
    {
        text ??= string.Empty;
        long end = Math.Min((long)start + Math.Max(count, 0), text.Length);
        int from = Math.Clamp(start, 0, text.Length);
        return text.Remove(from, (int)Math.Max(end - from, 0L));
    }
}
