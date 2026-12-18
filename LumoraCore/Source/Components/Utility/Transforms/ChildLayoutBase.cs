// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

// only the list owner edits it, the authority for a replicated layout or the machine itself for a local one
// child added fires on every peer so a guest appending to a replicated list would add its own entry
// membership deferred through the synchronous queue, an add mid hierarchy change mutates under the running walk -xlinka
public abstract class ChildLayoutBase : Component
{
    public readonly Sync<bool> AutoAddChildren;

    public readonly SyncFieldList<string> IgnoreTags;

    public readonly SyncList<LayoutItem> Items;

    private readonly List<LayoutItem> _ordered = new();
    private bool _orderDirty = true;

    protected ChildLayoutBase()
    {
        AutoAddChildren = new Sync<bool>(this, true);
        IgnoreTags = new SyncFieldList<string>();
        Items = new SyncList<LayoutItem>();
    }

    // a local layout belongs to its own machine and nothing it holds replicates, so a guest fills its own. a replicated
    // one is kept by the machine that made it, the host for the worlds own and for one whose maker left. the host
    // filling a guests list got refused on their body and in a Social world on their loose things too, and retried for
    // ever - xlinka
    private bool OwnsItems
    {
        get
        {
            if (IsLocalElement || IsMintedHere)
                return true;
            var world = World;
            if (world is not { IsAuthority: true } || ReferenceID.IsNull)
                return false;
            byte maker = ReferenceID.GetUserByte();
            return !RefIDConstants.IsValidUserByte(maker) || world.UserHoldingByte(maker) == null;
        }
    }

    public int ItemCount => Items.Count;

    public Slot? GetItem(int index) => Items[index].Root.Target;

    protected List<LayoutItem> OrderedItems
    {
        get
        {
            if (_orderDirty)
                RebuildOrder();
            return _ordered;
        }
    }

    public override void OnStart()
    {
        base.OnStart();
        var slot = Slot;
        if (slot == null)
            return;
        slot.OnChildAdded += SlotChildAdded;
        slot.OnChildRemoved += SlotChildRemoved;
        slot.ChildOrderChanged += SlotChildOrderChanged;
        Reconcile();
    }

    public override void OnDestroy()
    {
        var slot = Slot;
        if (slot != null)
        {
            slot.OnChildAdded -= SlotChildAdded;
            slot.OnChildRemoved -= SlotChildRemoved;
            slot.ChildOrderChanged -= SlotChildOrderChanged;
        }
        base.OnDestroy();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        _orderDirty = true;
    }

    // child order changed on any machine, re-read it
    private void SlotChildOrderChanged(Slot parent) => _orderDirty = true;

    private void SlotChildAdded(Slot parent, Slot child)
    {
        _orderDirty = true;
        if (!AutoAddChildren.Value || !OwnsItems)
            return;
        World.RunSynchronously(() => AddChild(child));
    }

    private void SlotChildRemoved(Slot parent, Slot child)
    {
        _orderDirty = true;
        if (!OwnsItems)
            return;
        World.RunSynchronously(() => RemoveChild(child));
    }

    [SyncMethod]
    public void Reconcile()
    {
        _orderDirty = true;
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || !OwnsItems)
            return;

        Items.RemoveAll(item =>
        {
            var root = item.Root.Target;
            return root == null || root.IsDestroyed || root.Parent != slot;
        });

        if (!AutoAddChildren.Value)
            return;

        foreach (var child in slot.Children)
            AddChild(child);
    }

    public void AddChild(Slot? child)
    {
        var slot = Slot;
        if (child == null || child.IsDestroyed || slot == null || child.Parent != slot)
            return;
        if (IsDestroyed || !OwnsItems || IsIgnored(child) || IndexOf(child) >= 0)
            return;

        var item = Items.Add();
        item.Root.Target = child;
        item.Position.DriveTarget(child.LocalPosition);
        _orderDirty = true;
    }

    public void RemoveChild(Slot? child)
    {
        // queued from child removed, a local layout torn down with its slot gets here after its list is gone
        if (IsDestroyed || !OwnsItems)
            return;
        Items.RemoveAll(item => item.Root.Target == child || item.Root.Target == null);
        _orderDirty = true;
    }

    protected int IndexOf(Slot child)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].Root.Target == child)
                return i;
        }
        return -1;
    }

    private bool IsIgnored(Slot child)
    {
        if (IgnoreTags.Count == 0)
            return false;
        string tag = child.Tag.Value;
        if (string.IsNullOrEmpty(tag))
            return false;
        for (int i = 0; i < IgnoreTags.Count; i++)
        {
            if (IgnoreTags[i] == tag)
                return true;
        }
        return false;
    }

    private void RebuildOrder()
    {
        _orderDirty = false;
        _ordered.Clear();
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || Items.Count == 0)
            return;

        foreach (var child in slot.Children)
        {
            int index = IndexOf(child);
            if (index >= 0)
                _ordered.Add(Items[index]);
        }
    }

    // every peer computes the same layout from the same replicated inputs, so keep the results off the wire
    protected static void Push(FieldDrive<float3> drive, in float3 value)
    {
        drive.LocalValueOnly = true;
        drive.SetValue(value);
    }

    protected static void Push(FieldDrive<floatQ> drive, in floatQ value)
    {
        drive.LocalValueOnly = true;
        drive.SetValue(value);
    }

    protected static float3 AxisVector(LayoutAxis axis, float distance) => axis switch
    {
        LayoutAxis.XPositive => new float3(distance, 0f, 0f),
        LayoutAxis.XNegative => new float3(-distance, 0f, 0f),
        LayoutAxis.YPositive => new float3(0f, distance, 0f),
        LayoutAxis.YNegative => new float3(0f, -distance, 0f),
        LayoutAxis.ZPositive => new float3(0f, 0f, distance),
        _ => new float3(0f, 0f, -distance),
    };

    protected static int AxisIndex(LayoutAxis axis) => (int)axis / 2;
}
