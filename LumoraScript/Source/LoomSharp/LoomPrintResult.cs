// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// Dropped = nodes the plain forms did not carry back exactly, written out whole instead. Whole = all of them were.
// Retries holds why each try before the last did not read back, empty when the first one did
public sealed class LoomPrintResult
{
    public string Text { get; }
    public LoomUnit Unit { get; }
    public IReadOnlyCollection<string> Dropped { get; }
    public bool Whole { get; }
    public IReadOnlyList<string> Retries { get; }

    internal LoomPrintResult(string text, LoomUnit unit, IReadOnlyCollection<string> dropped, bool whole, IReadOnlyList<string> retries)
    {
        Text = text;
        Unit = unit;
        Dropped = dropped;
        Whole = whole;
        Retries = retries;
    }
}
