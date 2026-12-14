// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;

namespace Lumora.Godot.Hooks;

public abstract class ComponentHook<D> : ComponentHook<D, IHook> where D : ImplementableComponent<IHook>
{
}

public abstract class ComponentHook<D, C> : Hook<D> where D : ImplementableComponent<C> where C : class, IHook
{
    protected SlotHook slotHook { get; private set; } = null!;

    // the slot's Node3D, shared by every component hook on the slot
    protected Node3D attachedNode { get; private set; } = null!;

    // false = hook places from the slot itself or places nothing. a slot with only these hooks leaves its node
    // unmoved, see SlotHook
    protected virtual bool ReadsNodePose => true;

    public override void Initialize()
    {
        slotHook = (SlotHook)Owner.Slot.Hook;
        attachedNode = slotHook.RequestNode3D(ReadsNodePose);
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (slotHook != null && !destroyingWorld)
        {
            slotHook.FreeNode3D(ReadsNodePose);
        }
        slotHook = null!;
        attachedNode = null!;
    }
}

