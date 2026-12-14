// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public readonly struct WorldDelegate
{
    public readonly RefID Target;
    public readonly string Method;
    public readonly Type Type;

    public WorldDelegate(RefID target, string method, Type type)
    {
        Target = target;
        Method = method;
        Type = type;
    }
}
