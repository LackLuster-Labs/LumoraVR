// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Touch;

// puts its own shapes into the contact pass every frame, sockets and plugs do so any receiver can feel them - xlinka
public interface IContactShapeSource
{
    bool IsDestroyed { get; }

    void Contribute(ContactManager manager, ulong frame, float delta);
}
