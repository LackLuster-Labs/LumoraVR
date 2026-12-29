// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Warden;

namespace Lumora.Core;

public interface IWorldElement : IPermissionTarget
{
    World World { get; }

    RefID ReferenceID { get; }

    bool IsInitialized { get; }

    bool IsDestroyed { get; }

    bool IsPersistent { get; }

    string ParentHierarchyToString();

    // PERMISSION GATE VIEW
    // pure reads, no policy. switch order is load-bearing so dont fuck with it, Slot and Component are Workers too
    // and a Worker inherits parent ownership, those two dont -xlinka

    ulong IPermissionTarget.Id => ReferenceID.RawValue;

    string IPermissionTarget.HierarchyPath => ParentHierarchyToString();

    bool IPermissionTarget.IsInitializing
        => this is SyncElement { IsInInitPhase: true } or SyncElement { IsLoading: true };

    PermissionTargetKind IPermissionTarget.PermissionKind => this switch
    {
        Slot _ => PermissionTargetKind.Slot,
        Component _ => PermissionTargetKind.Component,
        SyncElement _ => PermissionTargetKind.SyncElement,
        Worker _ => PermissionTargetKind.Worker,
        _ => PermissionTargetKind.Other
    };

    IPermissionTarget? IPermissionTarget.OwnershipParent => this switch
    {
        Slot _ => null,
        Component component => component.Slot,
        SyncElement syncElement => syncElement.Parent,
        Worker worker => worker.Parent,
        _ => null
    };

    IPermissionActor? IPermissionTarget.StructuralOwner => this switch
    {
        Slot slot => slot.ActiveUser,
        Component component => component.Slot?.ActiveUser,
        _ => null
    };

    IPermissionTarget? IPermissionTarget.SharedObjectRoot(IPermissionTarget other)
        => ObjectBoundary.SharedRoot(this, other as IWorldElement);

    bool IPermissionTarget.IsWearerMachinery => ObjectBoundary.IsWearerMachinery(this);

    bool IPermissionTarget.IsSlotPlacement => this is Networking.Sync.SyncElement { Parent: Slot slot } member
        && (ReferenceEquals(member, slot.ParentSlotRef) || ReferenceEquals(member, slot.OrderOffset));

    bool IPermissionTarget.IsUiState => this is SyncElement { IsUiState: true };

    bool IPermissionTarget.IsOperable => WorldOperables.Covers(this);

    bool IPermissionTarget.IsHostKept => this is SyncElement { IsHostKept: true };

    bool IPermissionTarget.IsInside(IPermissionTarget other)
    {
        var slot = ObjectBoundary.SlotOf(this);
        var top = ObjectBoundary.SlotOf(other as IWorldElement);
        return slot != null && top != null && OwnParts.IsUnder(slot, top);
    }

    bool IPermissionTarget.IsOwnPartOf(IPermissionTarget keeper)
    {
        var slot = ObjectBoundary.SlotOf(this);
        var top = ObjectBoundary.SlotOf(keeper as IWorldElement);
        if (slot == null || top == null || top.IsRootSlot)
            return false;
        for (var at = slot; ; at = at.Parent)
        {
            if (at == null || OwnParts.IsBody(at))
                return false;
            if (ReferenceEquals(at, top))
                break;
            if (ObjectBoundary.IsObjectRoot(at))
                return false;
        }
        return OwnParts.Above<Components.UserRoot>(top) == null;
    }

    bool IPermissionTarget.IsFreeToRemove => this is Slot { IsLocalElement: false, IsInOpenPanel: true };

    bool IPermissionTarget.IsWorldGiven => Components.Avatar.WorldInjected.Covers(this);

    // only on an explicit save/export, never on a per-write path -xlinka
    IPermissionCopyProtection? IPermissionTarget.CopyProtection
    {
        get
        {
            // a marker that blocks nothing, disabled or both toggles off, mustnt shadow an enabled one further up -xlinka
            if (this is IPermissionCopyProtection own && (own.BlocksSaveCopy || own.BlocksExport))
                return own;

            // climb owners until a slot turns up or the chain ends
            IWorldElement? node = this;
            for (int depth = 0; node != null && node is not Slot && depth < 8; depth++)
                node = (node as Component)?.Slot ?? (node as SyncElement)?.Parent ?? (node as Worker)?.Parent;

            var slot = node as Slot;
            while (slot != null)
            {
                var marker = slot.GetComponent<Component>(c => c is IPermissionCopyProtection);
                if (marker is IPermissionCopyProtection protection
                    && (protection.BlocksSaveCopy || protection.BlocksExport))
                    return protection;
                slot = slot.Parent;
            }

            return null;
        }
    }

    // structural ownership since a users allocation byte reads 0 on its own client till AllocationID syncs and
    // ActiveUserRoot lags the body, both would deny your own head/hands/nameplate. UserRootRef is set on both ends
    // the nearest user root owns, a user seated on an avatar hangs under the wearers root and stays their own -xlinka
    bool IPermissionTarget.IsUnderActorRoot(IPermissionActor actor)
    {
        if (actor?.RootElement is not Slot rootSlot)
        {
            return false;
        }

        // a component is under the root when its SLOT is, no slot yet = under nothing
        var slot = this as Slot ?? (this as Component)?.Slot;
        if (slot == null)
        {
            return false;
        }

        return OwnParts.IsUnder(slot, rootSlot);
    }

    // only called for elements already under the actor's root, so the walk ends there -xlinka
    bool IPermissionTarget.IsCarriedBy(IPermissionActor actor)
    {
        if (actor?.RootElement is not Slot rootSlot)
            return false;

        IWorldElement? node = this;
        for (int depth = 0; node != null && node is not Slot && depth < 8; depth++)
            node = (node as Component)?.Slot ?? (node as SyncElement)?.Parent ?? (node as Worker)?.Parent;

        var slot = node as Slot;
        // someone riding a chair the actor holds is still under their own root first, never carried -xlinka
        if (slot?.ActiveUserRoot?.Slot is { } nearest && !ReferenceEquals(nearest, rootSlot))
            return false;
        for (int depth = 0; slot != null && !ReferenceEquals(slot, rootSlot) && depth < 512; depth++)
        {
            if (slot.GrabSurface is { } surface && ReferenceEquals(surface.CurrentHolder, actor))
                return true;
            slot = slot.Parent;
        }
        return false;
    }
}
