// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script.LoomSharp;

// line and column count from 1, offset from 0
public readonly record struct LoomSpan(int Offset, int Length, int Line, int Column)
{
    public static readonly LoomSpan None = new(-1, 0, 0, 0);

    public bool IsNone => Offset < 0;

    public override string ToString() => IsNone ? "?" : $"{Line}:{Column}";
}
