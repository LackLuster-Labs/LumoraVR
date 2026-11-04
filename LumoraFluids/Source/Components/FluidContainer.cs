// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Fluids;

[ComponentCategory("Physics/Fluids")]
public sealed class FluidContainer : Component
{
    public readonly SyncRef<FluidSystem> Contents = new();
    // L
    public readonly Sync<float> Capacity = new(1f);
    // local
    public readonly Sync<float3> Spout = new();
    [NonPersistent]
    public readonly Sync<float> Litres = new(0f);

    public override void OnStart()
    {
        base.OnStart();
        FluidSpace.Ensure(World)?.Add(this);
    }

    public override void OnDestroy()
    {
        FluidSpace.Find(World)?.Remove(this);
        base.OnDestroy();
    }
}
