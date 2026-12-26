// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// enabled by listing every input type in "sig". only an overload whose output is its input type folds
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class VariadicAttribute : Attribute
{
    public const int Limit = 16;

    public int MaxInputs { get; }

    // for a negated op like Nand that cant just repeat its pair: every input but the last folds through this node's
    // inline pair first, then the node's own pair takes that and the last, so Nand of a, b, c is Nand(a & b, c)
    public Type? FoldsThrough { get; init; }

    public VariadicAttribute(int maxInputs = Limit)
    {
        MaxInputs = Math.Clamp(maxInputs, 2, Limit);
    }
}
