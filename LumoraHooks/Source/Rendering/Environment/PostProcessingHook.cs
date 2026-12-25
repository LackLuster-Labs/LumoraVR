// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

// the winning PostProcessing hands its layer to WorldLook, which lays the world's zones on it and gives SkyEnvironment
// the grade. the rest hand nothing - xlinka
[ImplementableHook(typeof(PostProcessing))]
public sealed class PostProcessingHook : ComponentHook<PostProcessing>
{
    private readonly PostLookLayer _layer = new();
    private World? _world;

    public static IHook<PostProcessing> Constructor() => new PostProcessingHook();

    public override void Initialize()
    {
        base.Initialize();
        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (Owner == null)
            return;
        _world = Owner.World;
        bool live = Owner.IsActivePost && Owner.Enabled && Owner.Slot?.IsActive == true;
        _layer.Clear();
        if (live)
            Owner.Contribute(_layer);
        WorldLook.SetGlobal(_world, this, live ? _layer : null, attachedNode);
    }

    public override void Destroy(bool destroyingWorld)
    {
        WorldLook.SetGlobal(_world, this, null, attachedNode);
        _world = null;
        base.Destroy(destroyingWorld);
    }
}
