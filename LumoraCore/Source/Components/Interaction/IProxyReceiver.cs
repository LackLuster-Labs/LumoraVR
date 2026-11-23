// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.Interaction;

// Releasing grip offers held objects in order; the first compatible reference is accepted.
public interface IProxyReceiver
{
    // true when one was consumed
    bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber);
}
