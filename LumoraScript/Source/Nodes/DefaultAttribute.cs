// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// one number fills every lane, a rotation spells all four. wins over a C# default
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class DefaultAttribute : Attribute
{
    public double[] Lanes { get; }

    public DefaultAttribute(params double[] lanes)
    {
        Lanes = lanes ?? Array.Empty<double>();
    }
}
