// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// character code only, never culture, every machine runs the graph and has to agree
[Node("Strings/Compare", Description = "Which way two texts go in order: -1 when a comes first, 1 when b does, 0 when they match. Goes by character code, so capitals come before small letters unless ignoreCase is on.",
    Keywords = "order, sort, alphabetical, compare strings, before, after")]
public sealed class CompareText : ValueNode
{
    [return: Port("order")]
    public static int Run(string? a, string? b, bool ignoreCase = false)
        => Math.Sign(string.Compare(a ?? string.Empty, b ?? string.Empty, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
}
