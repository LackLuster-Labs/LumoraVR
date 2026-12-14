// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Magnets;

// hierarchy overrides the stored occupancy reference because guests may reparent without permission to write it - xlinka
[ComponentCategory("Interaction/Magnets")]
public class MagnetSocket : Component, ICustomInspectorUI, IReparentBlock, IReleaseReturnBlock
{
    // max snap point distance, socket's local scale
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance;

    // max angle in degrees that still snaps, 180 = any
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxAngle;

    // glide seconds, 0 places instantly
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SettleTime;

    // takes an item as soon as it's in range, even while carried
    public readonly Sync<bool> AutoAttach;

    // only a magnet on the released object itself, never on a child
    public readonly Sync<bool> DirectOnly;

    // non-empty = only these magnets attach
    public readonly SyncRefList<Magnet> MagnetWhitelist;

    // non-empty = item needs at least one of these tags
    public readonly SyncFieldList<string> TagWhitelist;

    // every filter must accept
    public readonly SyncRefList<IMagnetFilter> Filters;

    public readonly SyncRef<Magnet> Attached;

    // lift the item out of this socket's hierarchy when grabbed away, so a release with no target doesn't drop it back in
    public readonly Sync<bool> UnparentOnDetach;

    // item up stays world up, only yaw from the socket
    public readonly Sync<bool> KeepItemUpright;

    // item settles at local scale 1 under the socket, whatever size it was carried at
    public readonly Sync<bool> ResetItemScale;

    // only found by magnets whose SocketWhitelist lists it, never by the world scan
    public readonly Sync<bool> ListedOnly;

    private MagnetRegistry? _registry;

    public MagnetSocket()
    {
        MaxDistance = new Sync<float>(this, 0.1f);
        MaxAngle = new Sync<float>(this, 180f);
        SettleTime = new Sync<float>(this, 0.15f);
        AutoAttach = new Sync<bool>(this, false);
        DirectOnly = new Sync<bool>(this, false);
        MagnetWhitelist = new SyncRefList<Magnet>(this);
        TagWhitelist = new SyncFieldList<string>(this);
        Filters = new SyncRefList<IMagnetFilter>(this);
        Attached = new SyncRef<Magnet>(this);
        UnparentOnDetach = new Sync<bool>(this, false);
        KeepItemUpright = new Sync<bool>(this, false);
        ResetItemScale = new Sync<bool>(this, false);
        ListedOnly = new Sync<bool>(this, false);
    }

    bool IReleaseReturnBlock.BlocksReturn => true;

    int IReleaseReturnBlock.ReturnBlockDepth => 0;

    // MaxDistance in world units
    public float WorldMaxDistance => Slot != null ? Slot.LocalScaleToGlobal(System.Math.Max(0f, MaxDistance.Value)) : 0f;

    // stored ref if it still points at a live child, else the child magnet actually sitting here
    public Magnet? CurrentItem
    {
        get
        {
            var stored = Attached.Target;
            if (IsHeldHere(stored))
                return stored;
            return FindChildItem();
        }
    }

    public bool Occupied => CurrentItem != null;

    // occupied socket owns its child's parentage, nothing else may reparent it
    public bool BlocksReparent => Occupied;

    public bool AllowsReparent(Slot target, Slot newParent)
    {
        var item = CurrentItem;
        return item == null || !ReferenceEquals(item.Slot, target);
    }

    public override void OnStart()
    {
        base.OnStart();
        _registry = MagnetRegistry.For(World);
        _registry?.Register(this);
    }

    public override void OnDestroy()
    {
        _registry?.Unregister(this);
        _registry = null;
        base.OnDestroy();
    }

    // ignores pose, CanAttach checks position and angle
    public bool Accepts(Magnet? magnet)
    {
        if (magnet == null || magnet.IsDestroyed || !magnet.Enabled.Value)
            return false;
        if (IsDestroyed || !Enabled.Value || Slot == null || Slot.IsDestroyed || !Slot.IsActive)
            return false;

        var itemSlot = magnet.Slot;
        if (itemSlot == null || itemSlot.IsDestroyed)
            return false;

        // a socket under the item it would take is a cycle, and an item can't hold itself
        if (ReferenceEquals(itemSlot, Slot) || Slot.IsDescendantOf(itemSlot))
            return false;

        var current = CurrentItem;
        if (current != null && !ReferenceEquals(current, magnet))
            return false;

        // DirectOnly = magnet must be on the released object itself so a pouch of magnet parts cant drop a child in here
        if (DirectOnly.Value && !magnet.IsOnCarriedRoot)
            return false;

        if (MagnetWhitelist.Count > 0 && !MagnetWhitelist.Contains(magnet))
            return false;

        if (TagWhitelist.Count > 0 && !HasAnyTag(magnet))
            return false;

        foreach (var filter in Filters)
        {
            if (filter == null)
                continue;
            if (filter is Component component && (component.IsDestroyed || !component.Enabled.Value))
                continue;
            if (!filter.Accept(magnet))
                return false;
        }
        return true;
    }

    // Accepts plus the pose test on the item's snap point and rotation
    public bool CanAttach(Magnet? magnet, in float3 worldPoint, in floatQ worldRotation, bool ignorePose = false)
    {
        if (!Accepts(magnet))
            return false;
        if (ignorePose)
            return true;

        float reach = WorldMaxDistance + (magnet?.WorldRadius ?? 0f);
        if (float3.DistanceSquared(worldPoint, Slot!.GlobalPosition) > reach * reach)
            return false;

        float limit = MaxAngle.Value;
        if (limit >= 180f)
            return true;
        return MagnetHelper.AngleDegrees(in worldRotation, Slot.GlobalRotation) <= limit;
    }

    // for ranking candidates
    public float DistanceTo(in float3 worldPoint)
        => Slot == null ? float.MaxValue : (worldPoint - Slot.GlobalPosition).Length;

    // socket local space, the item's landing point sits exactly on the socket origin
    public void ComputeItemPose(Magnet magnet, in float3 itemLocalScale, out float3 localPosition, out floatQ localRotation)
    {
        localRotation = ComputeItemRotation(magnet);
        var offset = magnet.LocalLandingPoint * itemLocalScale;
        localPosition = -(localRotation * offset);
    }

    // no-op when the gate refuses the write
    public void Claim(Magnet magnet)
    {
        if (magnet == null || magnet.IsDestroyed || IsDestroyed)
            return;
        if (!ReferenceEquals(Attached.Target, magnet) && Attached.IsWriteAllowedQuietly())
            Attached.Target = magnet;
    }

    // only if it's the one we hold
    public void ReleaseItem(Magnet magnet)
    {
        if (IsDestroyed)
            return;
        if (Attached.Target == null || !ReferenceEquals(Attached.Target, magnet))
            return;
        // occupancy follows the children even when the grabbing user can't write this cache -xlinka
        if (!Attached.IsWriteAllowedQuietly())
            return;
        Attached.Target = null!;
    }

    private floatQ ComputeItemRotation(Magnet magnet)
    {
        bool upright = KeepItemUpright.Value || magnet.KeepUpright.Value;
        if (!upright || Slot == null)
            return floatQ.Identity;

        // level the socket rotation about world up, then back into socket space, so a tilted shelf still stands its
        // bottles straight -xlinka
        var socketRotation = Slot.GlobalRotation;
        var forward = Flatten(socketRotation * float3.Forward);
        if (forward.LengthSquared < 1e-8f)
            forward = Flatten(socketRotation * float3.Up);
        if (forward.LengthSquared < 1e-8f)
            forward = float3.Forward;

        var world = MagnetHelper.Facing(forward.Normalized, float3.Up);
        return socketRotation.Inverse * world;
    }

    private static float3 Flatten(in float3 v) => new float3(v.x, 0f, v.z);

    private bool HasAnyTag(Magnet magnet)
    {
        foreach (var wanted in TagWhitelist)
        {
            if (string.IsNullOrEmpty(wanted))
                continue;
            foreach (var tag in magnet.Tags)
            {
                if (string.Equals(tag, wanted, StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    private bool IsHeldHere(Magnet? magnet)
    {
        if (magnet == null || magnet.IsDestroyed)
            return false;
        var itemSlot = magnet.Slot;
        return itemSlot != null && !itemSlot.IsDestroyed && ReferenceEquals(itemSlot.Parent, Slot);
    }

    private Magnet? FindChildItem()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return null;
        var children = slot.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var magnet = children[i].GetComponent<Magnet>();
            if (magnet != null && !magnet.IsDestroyed)
                return magnet;
        }
        return null;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var item = CurrentItem;
        InspectorStats.AddRow(ui, MagnetLocale.Holding,
            item?.Slot?.SlotName.Value is { } itemName ? itemName : MagnetLocale.Empty);
        InspectorStats.AddRow(ui, MagnetLocale.Reach, MagnetLocale.WorldMetres(WorldMaxDistance));
        InspectorStats.AddRow(ui, MagnetLocale.AngleLimit,
            MaxAngle.Value >= 180f ? MagnetLocale.AnyAngle : MagnetLocale.Degrees(MaxAngle.Value));
        InspectorStats.AddRow(ui, MagnetLocale.Mode, AutoAttach.Value ? MagnetLocale.AutoAttach : MagnetLocale.OnRelease);

        int candidates = 0;
        if (Slot != null && !Slot.IsDestroyed)
        {
            var magnets = new List<Magnet>();
            World?.RootSlot?.GetComponentsInChildren(magnets);
            for (int i = 0; i < magnets.Count; i++)
            {
                var magnet = magnets[i];
                if (magnet.Slot == null || ReferenceEquals(magnet, item))
                    continue;
                if (CanAttach(magnet, magnet.WorldSnapPoint, magnet.Slot.GlobalRotation))
                    candidates++;
            }
        }
        InspectorStats.AddRow(ui, MagnetLocale.InRange, candidates.ToString());
    }
}
