// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Physics;

public interface IColliderOwner
{
    bool Kinematic { get; }

    void OnColliderShapeChanged(Collider collider);

    void OnColliderAdded(Collider collider);

    void OnColliderRemoved(Collider collider);

    void PostprocessBoundsOffset(ref float3 offset);
}
