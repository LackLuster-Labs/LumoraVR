// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

public interface IImplementable : IWorldElement
{
    IHook Hook { get; }

    new World World { get; }

    Slot Slot { get; }
}

public interface IImplementable<C> : IImplementable where C : class, IHook
{
    new C Hook { get; }
}
