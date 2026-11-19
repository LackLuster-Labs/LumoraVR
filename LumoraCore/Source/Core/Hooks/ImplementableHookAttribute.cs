// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ImplementableHookAttribute : Attribute
{
    public Type[] Targets { get; }

    public ImplementableHookAttribute(params Type[] targets)
    {
        Targets = targets ?? Array.Empty<Type>();
    }
}
