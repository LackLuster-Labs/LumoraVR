// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// an input where no wire means something of its own. a handle reads null with no wire and with a wire that gives
// nothing, a value reads its default either way, and only no wire sets ctx.IsUnwired(port) and ctx.TookUnwired.
// a value typed on the card counts as a wire. a value input needs a node that takes the context, and Unset is
// what its empty field on the card says instead of a number that would read as set -xlinka
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class TellsUnwiredAttribute : Attribute
{
    public string? Unset { get; }

    public TellsUnwiredAttribute()
    {
    }

    public TellsUnwiredAttribute(string unset)
    {
        Unset = unset;
    }
}
