// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public interface IHook
{
    IImplementable Owner { get; }

    void AssignOwner(IImplementable owner);

    void RemoveOwner();

    // called after AssignOwner
    void Initialize();

    // runs every frame the component has changes
    void ApplyChanges();

    // arg is true when the whole world is going away, skip cleanup then
    void Destroy(bool destroyingWorld);
}

public interface IHook<T> : IHook, IDisposable where T : IImplementable
{
    new T Owner { get; }
}
