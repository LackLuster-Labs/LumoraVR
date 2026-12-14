// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// slot only drops keep the world pose and make an undo, other card kinds have to fall through to reference fields
[ComponentCategory("Utility/Inspectors")]
public class SlotReparentReceiver : Component, IGripReceiver
{
    public readonly SyncRef<Slot> NewParent;

    public SlotReparentReceiver()
    {
        NewParent = new SyncRef<Slot>(this);
    }

    public bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        var parent = NewParent.Target;
        if (parent == null || parent.IsDestroyed
            || InspectorAccessView.Refuses(parent, InspectorAccessView.Actor(World)))
            return false;

        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component component || component.Slot == null)
                continue;
            var proxy = component.Slot.GetComponent<ReferenceGrip>();
            if (proxy?.Target.Target is not Slot target || target.IsDestroyed)
                continue;

            if (InspectorAccessView.Refuses(target, InspectorAccessView.Actor(World)))
                continue;

            if (ReferenceEquals(target.Parent, parent))
                continue; // already there, nothing to do, but the drop is understood
            if (!ReparentGuard.CanReparent(target, parent))
                continue;

            var undo = SlotTransformUndoBatch.Begin(target, UndoLocale.Reparent(target.SlotName.Value));
            target.SetParent(parent, preserveGlobalTransform: true);
            if (!ReferenceEquals(target.Parent, parent))
                continue;
            InspectorUndo.Record(this, undo?.Commit());

            proxy.Consume(held[i], grabber);
            return true;
        }
        return false;
    }
}
