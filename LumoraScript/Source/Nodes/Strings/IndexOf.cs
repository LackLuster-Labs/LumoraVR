// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

[Node("Strings/Index Of", Description = "Where find first starts in text, or -1. With fromEnd, where it last starts, searching back from start or from the end.",
    Keywords = "find, search, position, locate, last index of")]
public sealed class IndexOf : ValueNode
{
    [return: Port("index")]
    public static int Run(string? text, string? find) => (text ?? string.Empty).IndexOf(find ?? string.Empty, StringComparison.Ordinal);

    [return: Port("index")]
    public static int Run(string? text, string? find, int start = -1, bool fromEnd = false)
    {
        text ??= string.Empty;
        bool fromLast = start < 0 || start >= text.Length;
        // an empty find matches where the search begins, same as Contains always finding it
        if (string.IsNullOrEmpty(find))
        {
            if (fromEnd)
                return fromLast ? text.Length : start;
            return start > text.Length ? -1 : Math.Max(start, 0);
        }
        if (text.Length == 0)
            return -1;
        // start is the last allowed start index, so the match may run past start
        if (fromEnd)
            return text.LastIndexOf(find, fromLast ? text.Length - 1 : (int)Math.Min((long)start + find.Length - 1, text.Length - 1), StringComparison.Ordinal);
        return start >= text.Length ? -1 : text.IndexOf(find, Math.Max(start, 0), StringComparison.Ordinal);
    }
}
