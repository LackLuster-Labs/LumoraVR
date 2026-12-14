// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.Network;

public abstract class DmxHandler : HandledConnection
{
    public readonly Sync<int> Universe = new();

    protected readonly List<DmxValueHandler> Values = new();

    protected virtual void ValuesChanged()
    {
    }

    internal void Register(DmxValueHandler value)
    {
        Values.Add(value);
        ValuesChanged();
    }

    internal void Unregister(DmxValueHandler value)
    {
        if (Values.Remove(value))
            ValuesChanged();
    }
}
