// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// a run of inputs that repeats, numbered from 1 like position1 color1 position2 color2. Group is how many inputs one
// repeat holds, the Run declares the starting count and "sig" holds any other count as a number. Defaults names a
// static (string name, int index, int count) -> object? on the node giving a repeat's default, null keeps the first
// repeat's own - xlinka
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RepeatsAttribute : Attribute
{
    public const int Limit = 32;

    public int Group { get; init; } = 1;

    public int Min { get; init; } = 2;

    public int Max { get; init; } = 16;

    public string? Defaults { get; init; }
}
