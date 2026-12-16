// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// shape is spelled like a Functions ports with the nodes own type parameters for types, "item:T|result:TTo"
// the card takes its types from a wired function by this, and a failed call shows on this nodes own card - xlinka
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class TakesFunctionAttribute : Attribute
{
    public TakesFunctionAttribute(string shape) => Shape = shape;

    public string Shape { get; }
}
