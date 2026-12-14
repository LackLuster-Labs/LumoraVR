// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Magnets;

// component not a delegate, filters have to be rebuildable from the save on every peer
// runs inside candidate scoring so keep Accept cheap and side-effect free -xlinka
public interface IMagnetFilter : IWorldElement
{
    // false rejects the item for this socket
    bool Accept(Magnet magnet);
}
