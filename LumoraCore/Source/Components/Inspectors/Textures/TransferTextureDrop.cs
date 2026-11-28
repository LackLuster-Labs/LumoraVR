// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components;

// Drops run on the dropper machine; the selected avatar sides are wizard view state.
[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class TransferTextureDrop : Component, IProxyReceiver
{
    public readonly SyncRef<TransferTextureWizard> Wizard = new();
    public readonly Sync<bool> IsTo = new();

    public bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        if (Wizard.Target is not { IsDestroyed: false } wizard)
            return false;
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component { Slot: { IsDestroyed: false } carried })
                continue;
            if (carried.GetComponent<ValueProxy>() != null)
                continue;
            var card = carried.GetComponent<ReferenceProxy>();
            var slot = card != null ? SlotOf(card.Target.Target) : carried;
            if (slot == null)
                continue;
            if (!wizard.Take(slot, IsTo.Value))
                return false;
            card?.Consume(held[i], grabber);
            return true;
        }
        return false;
    }

    private static Slot? SlotOf(IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 64; depth++)
        {
            if (element is Slot slot)
                return slot;
            if (element is Component component)
                return component.Slot;
            element = (element as Networking.Sync.SyncElement)?.Parent;
        }
        return null;
    }
}
