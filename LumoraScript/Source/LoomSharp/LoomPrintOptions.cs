// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script.LoomSharp;

public sealed class LoomPrintOptions
{
    public LoomLimits Limits { get; init; } = LoomLimits.Default;

    // path text for binding n, shown on its ref line. whoever holds the world fills it, the core knows no paths
    public Func<int, string?>? RefPath { get; init; }

    // every node written out whole, nothing else tried
    public bool Whole { get; init; }

    // a statement longer than this many characters breaks its calls over indented lines, 0 never breaks
    public int Width { get; init; }
}
