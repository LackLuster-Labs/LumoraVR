// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// Bound nesting and check stack space on recursive walks; text size is unrestricted. The printer falls back to lets/chains below the reader's depth limit. - xlinka
public sealed class LoomLimits
{
    public static readonly LoomLimits Default = new();

    public int MaxParseDepth { get; init; } = 128;
    public int MaxExpressionDepth { get; init; } = 20;
    public int MaxBlockDepth { get; init; } = 20;

    // layout lines matched to nodes by type after a hand edit, past this many cells it pairs them in order instead
    public long MaxMatchCells { get; init; } = 4_000_000;
}
