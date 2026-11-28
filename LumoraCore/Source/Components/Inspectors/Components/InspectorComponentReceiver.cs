// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components;

[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class InspectorComponentReceiver : Component, IProxyReceiver
{
    public readonly SyncRef<SceneInspectorPanel> Panel = new();

    public bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        if (Panel.Target is not { IsDestroyed: false } panel || panel.Selected.Target is not { IsDestroyed: false } slot)
            return false;
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component { Slot: { IsDestroyed: false } cardSlot } || cardSlot.GetComponent<ReferenceProxy>() is not { } card
                || card.Target.Target is not Component component || !ComponentTransfer.CanTransfer(component, slot))
                continue;
            if (!ComponentTransfer.Offer(this, component, slot))
                continue;
            card.Consume(held[i], grabber);
            return true;
        }
        return false;
    }
}
