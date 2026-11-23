// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Gizmos;

public interface IGizmoDragHost
{
    // handles cache the lookup and re-resolve once this reads true
    bool IsDestroyed { get; }

    void NotifyHandleDrag(bool dragging);
}
