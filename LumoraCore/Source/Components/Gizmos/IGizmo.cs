// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Gizmos;

public interface IGizmo
{
    bool IsActive { get; set; }

    void Setup(Slot targetSlot);

    Slot TargetSlot { get; }
}
