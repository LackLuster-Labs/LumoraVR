// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// on a bool input of an events Fires, the flow only runs when the input changed to Value since the last arrival Fires
// let through on this machine
// first one only stores it. no Value and any input type = any change counts, a destroyed object reads as null -xlinka
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class BecomesAttribute : Attribute
{
    public bool Value { get; }

    public bool Any { get; }

    public BecomesAttribute(bool value)
    {
        Value = value;
    }

    public BecomesAttribute()
    {
        Any = true;
    }
}
