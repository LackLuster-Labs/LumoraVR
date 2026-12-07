// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.Interaction;

// letting go of grip offers the held objects in order and the first compatible one is taken
public interface IGripReceiver
{
    // true when one was consumed
    bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber);
}
