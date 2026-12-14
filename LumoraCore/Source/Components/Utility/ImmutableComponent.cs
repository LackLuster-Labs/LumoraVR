// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// tooling protection, never gate writes, a nameplate rewrites itself constantly. to stop a write use Lumora.Warden
// any enabled marker at or above the slot protects it and a child cant mark itself back out
// one-way, a marked slot leaves the tree and the inspector wont reopen it, only code or undo clears the mark
[ComponentCategory("Utility")]
[SingleInstancePerSlot]
public class ImmutableComponent : Component, IReparentBlock, ICustomInspectorUI
{
    private static readonly object Gate = new();
    private static readonly Dictionary<Slot, ImmutableComponent> Marked = new();
    private static volatile int _markedCount;

    public static int MarkedSlotCount => _markedCount;

    public override void OnAwake()
    {
        base.OnAwake();
        Register();
    }

    public override void OnStart()
    {
        base.OnStart();
        // usually attached before its slot is parented, so register in OnStart under the slot it ended up on
        Register();
    }

    public override void OnDestroy()
    {
        var slot = Slot;
        if (slot != null)
        {
            lock (Gate)
            {
                if (Marked.TryGetValue(slot, out var current) && ReferenceEquals(current, this))
                {
                    Marked.Remove(slot);
                    _markedCount = Marked.Count;
                }
            }
        }
        base.OnDestroy();
    }

    private void Register()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || IsDestroyed)
            return;
        lock (Gate)
        {
            Marked[slot] = this;
            _markedCount = Marked.Count;
        }
    }

    public static bool IsProtected(Slot? slot)
    {
        if (slot == null || _markedCount == 0)
            return false;

        lock (Gate)
        {
            for (var current = slot; current != null && !current.IsDestroyed; current = current.Parent)
            {
                if (!Marked.TryGetValue(current, out var marker))
                    continue;
                if (marker != null && !marker.IsDestroyed && marker.Enabled.Value)
                    return true;
            }
        }
        return false;
    }

    // climbs to the owning slot like the permission gate, same depth stop
    public static bool IsProtected(IWorldElement? element)
    {
        if (element == null || _markedCount == 0)
            return false;

        // fully qualified Slot, inside a Component the bare name binds to the instance property not the type, cheers C#
        IWorldElement? node = element;
        for (int depth = 0; node != null && node is not Lumora.Core.Slot && depth < 8; depth++)
            node = (node as Component)?.Slot ?? (node as SyncElement)?.Parent ?? (node as Worker)?.Parent;

        return IsProtected(node as Lumora.Core.Slot);
    }

    // guard reaches this marker only by climbing from either end of the move, so a call means one end is protected
    public bool AllowsReparent(Slot target, Slot newParent) => false;

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, "Inspector.Immutable.Subtree".AsLocale("Subtree"),
            "Inspector.Immutable.Protected".AsLocale("protected from editing"));
        InspectorStats.AddRow(ui, "Inspector.Immutable.Writes".AsLocale("Datamodel writes"),
            "Inspector.Immutable.NotGated".AsLocale("not gated"));
        InspectorStats.AddRow(ui, "Inspector.Immutable.Marked".AsLocale("Marked slots in process"), _markedCount.ToString());
    }
}
