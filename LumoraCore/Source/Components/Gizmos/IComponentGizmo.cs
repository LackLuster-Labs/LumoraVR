// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Gizmos;

public interface IComponentGizmo
{
    bool IsActive { get; set; }

    Component? TargetComponent { get; }

    void Setup(Component target, User? owner);
}
