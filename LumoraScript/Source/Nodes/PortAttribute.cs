// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// without it the port is the parameter name, and the return value is "result"
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.ReturnValue, Inherited = false)]
public sealed class PortAttribute : Attribute
{
    public string Name { get; }

    public PortAttribute(string name)
    {
        Name = name;
    }
}
