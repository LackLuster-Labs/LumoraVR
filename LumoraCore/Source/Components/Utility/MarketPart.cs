// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Security;

namespace Lumora.Core.Components;

// on the root of a part somebody put into a market item that lets holders add parts. the item's protection stops
// at it, so the part stays the adder's to change, take back out or protect on its own
// only ever goes on while the part is still outside, a marker on the creator's own parts would let them out -xlinka
[ComponentCategory("Hidden")]
[SingleInstancePerSlot]
public sealed class MarketPart : Component
{
    [HideInInspector] public readonly Sync<string> Adder = new();

    public override void OnAwake()
    {
        base.OnAwake();
        Enabled.MarkNonDrivable();
        Adder.MarkNonDrivable();
    }

    // only on the attaching machine, never on a copy, paste or load
    public override void OnAttach()
    {
        base.OnAttach();
        var slot = Slot;
        var world = World;
        if (slot == null || world == null || !ItemSeals.RefusesPartMark(slot, ItemSeals.ActingAccount(world)))
            return;
        Logging.Logger.Log($"Market: a part mark can't go on '{slot.Name.Value}', it is already part of a market item");
        world.RunOnNextUpdate(() =>
        {
            if (!IsDestroyed)
                Destroy();
        });
    }

    internal void Write(string adder) => Adder.Value = adder;
}
