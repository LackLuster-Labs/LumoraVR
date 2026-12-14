// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.Sockets;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(Plug))]
public sealed class PlugHook : ComponentHook<Plug>
{
    public static IHook<Plug> Constructor() => new PlugHook();

    protected override bool ReadsNodePose => false;

    public override void Initialize()
    {
        base.Initialize();
        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (Owner == null || Owner.IsDestroyed)
            return;
        PlugMaterials.Push(Owner);
    }
}
