// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// separate from the row source so dragging the picture never pulls the field's wires - xlinka
[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class PictureSource : Component, IGripSource
{
    public readonly SyncRef<Component> Target = new();
    public readonly SyncRef<Slot> Area = new();

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        if (World == null || Target.Target is not { IsDestroyed: false } picture || !ReferenceGripSource.ContainsPoint(Area.Target, spawnPoint))
            return null;
        return ReferenceGrip.Spawn(World, picture, spawnPoint);
    }
}
