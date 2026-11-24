// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Core.Components.Avatar;

// Triggers delegate all seating state to Anchor/Release.
public interface ISeatTrigger
{
    Seat? Seat { get; }

    // the anchor this trigger drives, only seats so far. write triggers against this not Seat so other anchors
    // just work -xlinka
    IAvatarAnchor? Anchor => Seat;

    // false when the seat refused (occupied, filtered, not local)
    bool TrySit(User user);

    // false when there was nothing to release
    bool Release();
}
